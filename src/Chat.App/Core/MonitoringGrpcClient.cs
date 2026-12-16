using Chat.Contracts;
using Grpc.Core;
using Grpc.Net.Client;

namespace Chat.App.Core;

internal sealed class MonitoringGrpcClient : IDisposable
{
    private readonly GrpcChannel _channel;
    private readonly ChatMonitor.ChatMonitorClient _client;

    public MonitoringGrpcClient(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Informe o endpoint gRPC, por exemplo http://127.0.0.1:50051.");
        }

        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
        _channel = GrpcChannel.ForAddress(uri);
        _client = new ChatMonitor.ChatMonitorClient(_channel);
    }

    public async Task PublishAsync(AlertNotification alert, CancellationToken cancellationToken)
    {
        var request = new AlertRequest
        {
            Sender = alert.Sender,
            Content = alert.Content,
            Keyword = alert.Keyword,
            TimestampUtc = alert.Timestamp.ToUniversalTime().ToString("O")
        };

        await _client.PublishAlertAsync(
            request,
            deadline: DateTime.UtcNow.AddSeconds(5),
            cancellationToken: cancellationToken).ResponseAsync;
    }

    public void Dispose() => _channel.Dispose();
}
