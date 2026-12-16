using System.Text.Json;
using Apache.NMS;
using Apache.NMS.ActiveMQ;

namespace Chat.App.Core;

internal sealed class ActiveMqTopicSubscriber(
    string brokerAddress,
    string topicName,
    Action<AlertNotification> alertReceived) 
{
    public Task RunAsync(CancellationToken cancellationToken) =>
        Task.Run(() => Subscribe(cancellationToken), CancellationToken.None);

    private void Subscribe(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory(brokerAddress)
        {
            RequestTimeout = 5000
        };
        using var connection = factory.CreateConnection();
        using var session = connection.CreateSession(AcknowledgementMode.ClientAcknowledge);
        using var consumer = session.CreateConsumer(session.GetTopic(topicName));
        connection.Start();

        while (!cancellationToken.IsCancellationRequested)
        {
            var message = consumer.Receive(TimeSpan.FromMilliseconds(250));
            if (message is null)
            {
                continue;
            }

            if (message is not ITextMessage textMessage || string.IsNullOrWhiteSpace(textMessage.Text))
            {
                throw new InvalidDataException("O tópico recebeu uma notificação sem texto.");
            }

            var alert = JsonSerializer.Deserialize<AlertNotification>(textMessage.Text)
                ?? throw new InvalidDataException("O tópico recebeu uma notificação inválida.");
            message.Acknowledge();
            alertReceived(alert);
        }
    }
}
