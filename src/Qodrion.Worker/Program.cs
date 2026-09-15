using Qodrion.Worker;
using Qodrion.Worker.Messaging;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IWindowsAgentBuildPublisher, RabbitMqWindowsAgentBuildPublisher>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<ScanWorker>();
builder.Services.AddHostedService<RemediationWorker>();
builder.Services.AddHostedService<WindowsAgentResultConsumer>();

var host = builder.Build();
host.Run();
