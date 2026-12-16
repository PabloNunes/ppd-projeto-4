using System.Collections.ObjectModel;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Chat.App.Core;

namespace Chat.App;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> _history = [];
    private CancellationTokenSource? _roleCancellation;
    private Task? _roleTask;
    private ChatTcpServer? _server;
    private ChatTcpClient? _chatClient;
    private MonitoringGrpcClient? _grpcClient;
    private bool _allowClose;

    public MainWindow()
    {
        InitializeComponent();
        HistoryList.ItemsSource = _history;
        RoleInput.SelectionChanged += (_, _) => UpdateRoleControls();
        StartButton.Click += StartRole;
        StopButton.Click += StopRole;
        SendButton.Click += SendMessage;
        MessageInput.KeyDown += async (_, args) =>
        {
            if (args.Key == Avalonia.Input.Key.Enter)
            {
                await SendUserMessageAsync();
            }
        };
        Closing += OnClosing;
        UpdateRoleControls();
    }

    private void UpdateRoleControls()
    {
        var role = RoleInput.SelectedIndex;
        var isSpy = role == 0;
        var isUser = role == 1;
        SpySettings.IsVisible = isSpy;
        HostSettings.IsVisible = isUser;
        PortInput.IsEnabled = isSpy || isUser;
        MediatorSettings.IsVisible = role == 2;
        NameInput.IsVisible = isUser;
        StartButton.Content = role switch
        {
            0 => "Iniciar espião",
            1 => "Conectar ao chat",
            _ => "Assinar tópico"
        };
    }

    private async void StartRole(object? sender, RoutedEventArgs args)
    {
        StartButton.IsEnabled = false;
        ErrorPanel.IsVisible = false;
        try
        {
            switch (RoleInput.SelectedIndex)
            {
                case 0:
                    StartSpy();
                    break;
                case 1:
                    await ConnectUserAsync();
                    break;
                case 2:
                    StartMediator();
                    break;
                default:
                    throw new InvalidOperationException("Selecione um papel.");
            }

            RoleInput.IsEnabled = false;
            StopButton.IsEnabled = true;
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
            StartButton.IsEnabled = true;
        }
    }

    private void StartSpy()
    {
        if (!int.TryParse(PortInput.Text, out var port) || port is < 1 or > 65535)
        {
            throw new ArgumentException("Informe uma porta TCP válida entre 1 e 65535.");
        }

        var keywords = SuspiciousWordMatcher.Parse(KeywordsInput.Text ?? string.Empty);
        _grpcClient = new MonitoringGrpcClient(RpcInput.Text?.Trim() ?? string.Empty);
        _roleCancellation = new CancellationTokenSource();
        _server = new ChatTcpServer(port, MonitorMessageAsync, AddChatMessage, ShowError);
        try
        {
            _server.Start();
        }
        catch
        {
            _grpcClient.Dispose();
            _grpcClient = null;
            _roleCancellation.Dispose();
            _roleCancellation = null;
            throw;
        }

        StatusText.Text = $"Espião ouvindo na porta TCP {port}. Termos: {string.Join(", ", keywords)}";
        AddHistory("Sistema", "Aguardando usuários...");
    }

    private async Task ConnectUserAsync()
    {
        var name = NameInput.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Informe um nome para entrar no chat.");
        }

        if (!int.TryParse(PortInput.Text, out var port) || port is < 1 or > 65535)
        {
            throw new ArgumentException("Informe uma porta TCP válida entre 1 e 65535.");
        }

        _roleCancellation = new CancellationTokenSource();
        _chatClient = new ChatTcpClient();
        _chatClient.MessageReceived += AddChatMessage;
        _chatClient.ErrorOccurred += ShowError;
        try
        {
            await _chatClient.ConnectAsync(
                HostInput.Text?.Trim() ?? string.Empty, port, name, _roleCancellation.Token);
        }
        catch
        {
            await _chatClient.DisposeAsync();
            _chatClient = null;
            _roleCancellation.Dispose();
            _roleCancellation = null;
            throw;
        }

        MessageInput.IsEnabled = true;
        SendButton.IsEnabled = true;
        MessageInput.Focus();
        StatusText.Text = $"Conectado ao espião em {HostInput.Text}:{port}.";
        AddHistory("Sistema", "Conectado ao chat.");
    }

    private void StartMediator()
    {
        var broker = BrokerInput.Text?.Trim() ?? string.Empty;
        var topic = TopicInput.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(broker) || string.IsNullOrWhiteSpace(topic))
        {
            throw new ArgumentException("Informe o endereço do broker e o nome do tópico.");
        }

        _roleCancellation = new CancellationTokenSource();
        var subscriber = new ActiveMqTopicSubscriber(broker, topic, AddAlert);
        _roleTask = subscriber.RunAsync(_roleCancellation.Token);
        _ = ObserveSubscriberAsync(_roleTask);
        StatusText.Text = $"Assinando o tópico {topic} em {broker}.";
    }

    private async Task MonitorMessageAsync(ChatMessage message)
    {
        var words = SuspiciousWordMatcher.Parse(KeywordsInput.Text ?? string.Empty);
        var matchedWord = SuspiciousWordMatcher.FindMatch(message.Text, words);
        if (matchedWord is null)
        {
            return;
        }

        var alert = new AlertNotification(message.Name, message.Text, matchedWord, message.Timestamp);
        await _grpcClient!.PublishAsync(alert, _roleCancellation!.Token);
        AddHistory("Alerta enviado", $"“{matchedWord}” em mensagem de {message.Name}");
    }

    private async Task ObserveSubscriberAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException) when (_roleCancellation?.IsCancellationRequested == true)
        {
        }
        catch (Exception exception)
        {
            ShowError($"Não foi possível consumir o tópico: {exception.Message}");
        }
    }

    private async void SendMessage(object? sender, RoutedEventArgs args) =>
        await SendUserMessageAsync();

    private async Task SendUserMessageAsync()
    {
        var text = MessageInput.Text?.Trim() ?? string.Empty;
        if (text.Length == 0 || _chatClient is null)
        {
            return;
        }

        try
        {
            await _chatClient.SendMessageAsync(text, _roleCancellation!.Token);
            MessageInput.Clear();
        }
        catch (Exception exception)
        {
            ShowError($"Não foi possível enviar a mensagem: {exception.Message}");
        }
    }

    private async void StopRole(object? sender, RoutedEventArgs args) =>
        await StopRoleAsync();

    private async Task StopRoleAsync()
    {
        _roleCancellation?.Cancel();
        if (_server is not null)
        {
            await _server.DisposeAsync();
            _server = null;
        }

        if (_chatClient is not null)
        {
            await _chatClient.DisposeAsync();
            _chatClient = null;
        }

        if (_roleTask is not null)
        {
            try
            {
                await _roleTask;
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                ShowError($"Não foi possível encerrar o assinante: {exception.Message}");
            }

            _roleTask = null;
        }

        _grpcClient?.Dispose();
        _grpcClient = null;
        _roleCancellation?.Dispose();
        _roleCancellation = null;
        MessageInput.IsEnabled = false;
        SendButton.IsEnabled = false;
        StopButton.IsEnabled = false;
        RoleInput.IsEnabled = true;
        StartButton.IsEnabled = true;
        StatusText.Text = "Parado.";
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_allowClose || _roleCancellation is null)
        {
            return;
        }

        args.Cancel = true;
        await StopRoleAsync();
        _allowClose = true;
        Close();
    }

    private void AddChatMessage(ChatMessage message) =>
        Dispatcher.UIThread.Post(() => AddHistory(message.Name, message.Text));

    private void AddAlert(AlertNotification alert) =>
        Dispatcher.UIThread.Post(() =>
        {
            AddHistory(
                $"ALERTA · {alert.Keyword}",
                $"{alert.Sender}: {alert.Content} ({alert.Timestamp.ToLocalTime():T})");
        });

    private void AddHistory(string source, string text) =>
        Dispatcher.UIThread.Post(() =>
        {
            _history.Add($"[{DateTime.Now:T}] {source}: {text}");
            if (_history.Count > 500)
            {
                _history.RemoveAt(0);
            }

            HistoryList.ScrollIntoView(_history[^1]);
        });

    private void ShowError(string message) =>
        Dispatcher.UIThread.Post(() =>
        {
            ErrorText.Text = message;
            ErrorPanel.IsVisible = true;
            StatusText.Text = "Ocorreu um erro.";
        });
}
