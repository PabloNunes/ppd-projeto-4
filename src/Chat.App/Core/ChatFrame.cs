namespace Chat.App.Core;

internal sealed record ChatFrame(string Type, string Name, string Text, DateTimeOffset Timestamp);

public sealed record ChatMessage(string Name, string Text, DateTimeOffset Timestamp, bool IsSystem = false);

public sealed record AlertNotification(
    string Sender,
    string Content,
    string Keyword,
    DateTimeOffset Timestamp);
