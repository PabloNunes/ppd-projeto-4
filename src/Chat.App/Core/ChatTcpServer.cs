using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Chat.App.Core;

internal sealed class ChatTcpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<TcpClient, ConnectedClient> _clients = new();
    private readonly Func<ChatMessage, Task> _monitorMessage;
    private readonly Action<ChatMessage> _messageReceived;
    private readonly Action<string> _errorOccurred;
    private readonly ConcurrentBag<Task> _clientTasks = [];
    private Task? _acceptTask;

    public ChatTcpServer(
        int port,
        Func<ChatMessage, Task> monitorMessage,
        Action<ChatMessage> messageReceived,
        Action<string> errorOccurred)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _monitorMessage = monitorMessage;
        _messageReceived = messageReceived;
        _errorOccurred = errorOccurred;
    }

    public void Start()
    {
        _listener.Start();
        _acceptTask = AcceptLoopAsync(_stop.Token);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        foreach (var client in _clients.Keys)
        {
            client.Dispose();
        }

        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask;
            }
            catch (OperationCanceledException)
            {
            }
        }

        await Task.WhenAll(_clientTasks);
        _stop.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var tcpClient = await _listener.AcceptTcpClientAsync(cancellationToken);
                var client = new ConnectedClient(tcpClient);
                _clients.TryAdd(tcpClient, client);
                _clientTasks.Add(HandleClientAsync(client, cancellationToken));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (SocketException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task HandleClientAsync(ConnectedClient client, CancellationToken cancellationToken)
    {
        try
        {
            var stream = client.TcpClient.GetStream();
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), leaveOpen: true);
            client.Writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    break;
                }

                var frame = JsonSerializer.Deserialize<ChatFrame>(line)
                    ?? throw new InvalidDataException("Um cliente enviou uma mensagem inválida.");
                if (frame.Type == "join")
                {
                    if (string.IsNullOrWhiteSpace(frame.Name))
                    {
                        throw new InvalidDataException("O cliente precisa informar um nome.");
                    }

                    client.Name = frame.Name.Trim();
                    await BroadcastAsync(new ChatMessage(
                        "Sistema", $"{client.Name} entrou no chat.", DateTimeOffset.UtcNow, true), cancellationToken);
                }
                else if (frame.Type == "message" && client.Name is not null &&
                         !string.IsNullOrWhiteSpace(frame.Text))
                {
                    var message = new ChatMessage(
                        client.Name, frame.Text.Trim(), DateTimeOffset.UtcNow);
                    try
                    {
                        await _monitorMessage(message);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception exception)
                    {
                        _errorOccurred($"A mensagem foi entregue ao chat, mas não foi possível notificar o MOM: {exception.Message}");
                    }

                    await BroadcastAsync(message, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or SocketException or JsonException or InvalidDataException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                _errorOccurred($"Conexão de um usuário encerrada: {exception.Message}");
            }
        }
        finally
        {
            _clients.TryRemove(client.TcpClient, out _);
            client.Dispose();
            if (client.Name is not null && !cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await BroadcastAsync(new ChatMessage(
                        "Sistema", $"{client.Name} saiu do chat.", DateTimeOffset.UtcNow, true), cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                }
            }
        }
    }

    private async Task BroadcastAsync(ChatMessage message, CancellationToken cancellationToken)
    {
        _messageReceived(message);
        var frame = new ChatFrame("broadcast", message.Name, message.Text, message.Timestamp);
        var json = JsonSerializer.Serialize(frame);
        var writes = _clients.Values.Select(client => SendSafelyAsync(client, json, cancellationToken));
        await Task.WhenAll(writes);
    }

    private async Task SendSafelyAsync(ConnectedClient client, string line, CancellationToken cancellationToken)
    {
        try
        {
            await client.SendAsync(line, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException)
        {
            _clients.TryRemove(client.TcpClient, out _);
            client.Dispose();
        }
    }

    private sealed class ConnectedClient(TcpClient tcpClient) : IDisposable
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public TcpClient TcpClient { get; } = tcpClient;
        public StreamWriter? Writer { get; set; }
        public string? Name { get; set; }

        public async Task SendAsync(string line, CancellationToken cancellationToken)
        {
            if (Writer is null)
            {
                return;
            }

            await _writeLock.WaitAsync(cancellationToken);
            try
            {
                await Writer.WriteLineAsync(line.AsMemory(), cancellationToken);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void Dispose()
        {
            TcpClient.Dispose();
        }
    }
}
