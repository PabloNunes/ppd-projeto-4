using System.Text.Json;
using Apache.NMS;
using Apache.NMS.ActiveMQ;
using Chat.Contracts;
using Grpc.Core;

namespace Chat.RpcService;

public sealed class AlertTopicPublisher
{
    private readonly string _brokerAddress =
        Environment.GetEnvironmentVariable("CHAT_BROKER_URL") ?? "tcp://127.0.0.1:61616";
    private readonly string _topicName =
        Environment.GetEnvironmentVariable("CHAT_TOPIC") ?? "chat.alertas";

    public void Publish(AlertRequest request)
    {
        if (!DateTimeOffset.TryParse(request.TimestampUtc, out var timestamp))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "O horário da notificação é inválido."));
        }

        var notification = new
        {
            Sender = request.Sender,
            Content = request.Content,
            Keyword = request.Keyword,
            Timestamp = timestamp
        };

        var factory = new ConnectionFactory(_brokerAddress)
        {
            RequestTimeout = 5000,
            AlwaysSyncSend = true
        };

        try
        {
            using var connection = factory.CreateConnection();
            using var session = connection.CreateSession();
            using var producer = session.CreateProducer(session.GetTopic(_topicName));
            producer.DeliveryMode = MsgDeliveryMode.Persistent;
            connection.Start();
            producer.Send(session.CreateTextMessage(JsonSerializer.Serialize(notification)));
        }
        catch (Exception exception)
        {
            throw new RpcException(
                new Status(StatusCode.Unavailable, $"Não foi possível publicar no ActiveMQ: {exception.Message}"));
        }
    }
}
