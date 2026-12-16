using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Chat.App.Core;

internal sealed class ChatTcpClient : IAsyncDisposable
{
    private readonly TcpClient _client = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private Task? _readTask;

    public event Action<ChatMessage>? MessageReceived;
    public event Action<string>? ErrorOccurred;

    public async Task ConnectAsync(string host, int port, string name, CancellationToken cancellationToken)
    {
        await _client.ConnectAsync(host, port, cancellationToken);
        var stream = _client.GetStream();
        _reader = new StreamReader(stream, new UTF8Encoding(false, true), leaveOpen: true);
        _writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        await WriteAsync(new ChatFrame("join", name, string.Empty, DateTimeOffset.UtcNow), cancellationToken);
        _readTask = ReadLoopAsync(_stop.Token);
    }

    public Task SendMessageAsync(string message, CancellationToken cancellationToken) =>
        WriteAsync(new ChatFrame("message", string.Empty, message, DateTimeOffset.UtcNow), cancellationToken);

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _client.Dispose();

        if (_readTask is not null)
        {
            try
            {
                await _readTask;
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        _reader?.Dispose();
        _writer?.Dispose();
        _writeLock.Dispose();
        _stop.Dispose();
    }

    private async Task WriteAsync(ChatFrame frame, CancellationToken cancellationToken)
    {
        var writer = _writer ?? throw new InvalidOperationException("Conecte-se ao chat antes de enviar mensagens.");
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(frame).AsMemory(), cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await _reader!.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        ErrorOccurred?.Invoke("O espião encerrou a conexão.");
                    }

                    break;
                }

                var frame = JsonSerializer.Deserialize<ChatFrame>(line)
                    ?? throw new InvalidDataException("O servidor enviou uma mensagem inválida.");
                if (frame.Type == "broadcast")
                {
                    MessageReceived?.Invoke(new ChatMessage(
                        frame.Name, frame.Text, frame.Timestamp, frame.Name == "Sistema"));
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or SocketException or JsonException)
        {
            ErrorOccurred?.Invoke($"Conexão com o espião encerrada: {exception.Message}");
        }
    }
}
