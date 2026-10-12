using Microsoft.Extensions.Options;
using Qodrion.Worker;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Git;
using Qodrion.Worker.Messaging;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IWindowsAgentBuildPublisher, RabbitMqWindowsAgentBuildPublisher>();
builder.Services.AddSingleton<IGitCloneExecutor, GitCloneExecutor>();

// QODR-0112 — opt-in canlı OSV.dev sorgusu (varsayılan kapalı, bkz. CveLookupOptions).
builder.Services.Configure<CveLookupOptions>(builder.Configuration.GetSection(CveLookupOptions.SectionName));
builder.Services.AddHttpClient<IOsvVulnerabilityClient, OsvVulnerabilityClient>((sp, client) =>
{
    var timeoutSeconds = sp.GetRequiredService<IOptions<CveLookupOptions>>().Value.TimeoutSeconds;
    client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
});
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<ScanWorker>();
builder.Services.AddHostedService<RemediationWorker>();
builder.Services.AddHostedService<WindowsAgentResultConsumer>();

var host = builder.Build();
host.Run();
