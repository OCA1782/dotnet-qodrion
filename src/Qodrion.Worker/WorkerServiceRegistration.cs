using Microsoft.Extensions.Options;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Git;
using Qodrion.Worker.Messaging;

namespace Qodrion.Worker;

/// <summary>
/// QODR-0160 — Worker'ın DI kayıtları. Eskiden doğrudan Program.cs'teydi (test
/// edilemiyordu); artık ayrı, test edilebilir bir uzantı metodu.
/// </summary>
public static class WorkerServiceRegistration
{
    public static IServiceCollection AddQodrionWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.AddSingleton<IWindowsAgentBuildPublisher, RabbitMqWindowsAgentBuildPublisher>();
        services.AddSingleton<IGitCloneExecutor, GitCloneExecutor>();

        // QODR-0112 — opt-in canlı OSV.dev sorgusu (varsayılan kapalı, bkz. CveLookupOptions).
        services.Configure<CveLookupOptions>(configuration.GetSection(CveLookupOptions.SectionName));
        services.AddHttpClient<IOsvVulnerabilityClient, OsvVulnerabilityClient>((sp, client) =>
        {
            var timeoutSeconds = sp.GetRequiredService<IOptions<CveLookupOptions>>().Value.TimeoutSeconds;
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        });
        services.AddHostedService<Worker>();
        services.AddHostedService<ScanWorker>();
        services.AddHostedService<RemediationWorker>();
        services.AddHostedService<WindowsAgentResultConsumer>();
        return services;
    }
}
