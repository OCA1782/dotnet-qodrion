using Qodrion.Worker;
using Qodrion.Worker.Messaging;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<ScanWorker>();
builder.Services.AddHostedService<RemediationWorker>();

var host = builder.Build();
host.Run();
