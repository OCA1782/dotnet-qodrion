using Qodrion.WindowsAgent;
using Qodrion.WindowsAgent.Messaging;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddHostedService<WindowsAgentWorker>();
builder.Services.AddHostedService<HeartbeatPublisher>();

var host = builder.Build();
host.Run();
