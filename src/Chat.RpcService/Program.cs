using Microsoft.AspNetCore.Server.Kestrel.Core;
using Chat.RpcService;

var builder = WebApplication.CreateBuilder(args);
var port = int.TryParse(Environment.GetEnvironmentVariable("CHAT_RPC_PORT"), out var configuredPort)
    ? configuredPort
    : 50051;
builder.WebHost.ConfigureKestrel(options =>
    options.ListenAnyIP(port, listen => listen.Protocols = HttpProtocols.Http2));
builder.Services.AddGrpc();
builder.Services.AddSingleton<AlertTopicPublisher>();

var app = builder.Build();
app.MapGrpcService<ChatMonitorService>();
app.MapGet("/", () => "Chat Monitor RPC is running. Use a gRPC client.");
app.Run();
