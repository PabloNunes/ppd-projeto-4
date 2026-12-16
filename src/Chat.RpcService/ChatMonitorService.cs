using Chat.Contracts;
using Grpc.Core;

namespace Chat.RpcService;

public sealed class ChatMonitorService(AlertTopicPublisher publisher) : ChatMonitor.ChatMonitorBase
{
    public override Task<AlertReply> PublishAlert(AlertRequest request, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Sender) ||
            string.IsNullOrWhiteSpace(request.Content) ||
            string.IsNullOrWhiteSpace(request.Keyword))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "A notificação está incompleta."));
        }

        publisher.Publish(request);
        return Task.FromResult(new AlertReply { Accepted = true });
    }
}
