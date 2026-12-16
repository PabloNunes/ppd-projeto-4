using Chat.App.Core;
using System.Net;
using System.Net.Sockets;

namespace Chat.Tests;

public sealed class SuspiciousWordMatcherTests
{
    [Fact]
    public void FindMatch_ReturnsFirstTermIgnoringCase()
    {
        var words = SuspiciousWordMatcher.Parse("fraude, golpe, urgente");

        var match = SuspiciousWordMatcher.FindMatch("Isso parece URGENTE!", words);

        Assert.Equal("urgente", match);
    }

    [Fact]
    public void Parse_RemovesDuplicatesAndWhitespace()
    {
        var words = SuspiciousWordMatcher.Parse(" fraude, FRAUDE , golpe ");

        Assert.Equal(["fraude", "golpe"], words);
    }

    [Fact]
    public void Parse_RejectsEmptyTerms()
    {
        Assert.Throws<ArgumentException>(() => SuspiciousWordMatcher.Parse(" , "));
    }

    [Fact]
    public async Task ChatServer_ForwardsMessagesAndInvokesMonitor()
    {
        var port = GetFreePort();
        var monitoredMessage = new TaskCompletionSource<ChatMessage>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveredMessage = new TaskCompletionSource<ChatMessage>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using var server = new ChatTcpServer(
            port,
            message =>
            {
                monitoredMessage.TrySetResult(message);
                return Task.CompletedTask;
            },
            _ => { },
            _ => { });
        server.Start();

        await using var sender = new ChatTcpClient();
        await using var receiver = new ChatTcpClient();
        receiver.MessageReceived += message =>
        {
            if (message.Name == "Ana" && message.Text == "mensagem de teste")
            {
                deliveredMessage.TrySetResult(message);
            }
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await sender.ConnectAsync("127.0.0.1", port, "Ana", timeout.Token);
        await receiver.ConnectAsync("127.0.0.1", port, "Bia", timeout.Token);
        await sender.SendMessageAsync("mensagem de teste", timeout.Token);

        var monitored = await monitoredMessage.Task.WaitAsync(timeout.Token);
        var delivered = await deliveredMessage.Task.WaitAsync(timeout.Token);
        Assert.Equal("Ana", monitored.Name);
        Assert.Equal("mensagem de teste", delivered.Text);
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
