using Microsoft.Extensions.Options;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.BuildTest;
using Qodrion.Worker.Git;
using Qodrion.Worker.Isolation;
using Qodrion.Worker.Remediation;
using Qodrion.Messaging;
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

        // QODR-0178 — OpenTelemetry (metrik + iz); OTEL_EXPORTER_OTLP_ENDPOINT varsa OTLP'ye aktarır.
        services.AddQodrionTelemetry(configuration, "qodrion-worker", [WorkerTelemetry.MeterName, "Qodrion.Messaging"], [WorkerTelemetry.ActivitySourceName]);
        services.AddSingleton<IWindowsAgentBuildPublisher, RabbitMqWindowsAgentBuildPublisher>();
        services.AddSingleton<IGitCloneExecutor, GitCloneExecutor>();

        // QODR-0168 — analyzer'lar varsayılan olarak ayrı child process'te çalışır (AnalyzerIsolation:Enabled=false → in-process).
        services.Configure<AnalyzerIsolationOptions>(configuration.GetSection(AnalyzerIsolationOptions.SectionName));
        services.AddSingleton<IAnalyzerExecutor>(sp => sp.GetRequiredService<IOptions<AnalyzerIsolationOptions>>().Value.Enabled
            ? ActivatorUtilities.CreateInstance<ChildProcessAnalyzerExecutor>(sp)
            : new InProcessAnalyzerExecutor());

        // QODR-0175 — remediation dry-run'ı geçici kopyada build/test ile doğrular (BuildTest motoru; kapalı/SDK yoksa NotRun).
        services.AddSingleton<IRemediationBuildVerifier, BuildTestRemediationVerifier>();

        // QODR-0173 — Build/Test motoru: taranan kodu ÇALIŞTIRIR; operatör opt-in'i olmadan (BuildTest:Enabled) hiçbir şey çalışmaz.
        services.Configure<BuildTestOptions>(configuration.GetSection(BuildTestOptions.SectionName));
        services.AddSingleton<IProcessExecutor, ProcessExecutor>();
        services.AddSingleton<IBuildTestRunner, BuildTestRunner>();

        // QODR-0112/0169 — canlı OSV.dev sorgusu (varsayılan AÇIK, opt-out; önbellekli ve fail-open, bkz. CveLookupOptions).
        services.Configure<CveLookupOptions>(configuration.GetSection(CveLookupOptions.SectionName));
        services.AddHttpClient("osv", (sp, client) =>
        {
            var timeoutSeconds = sp.GetRequiredService<IOptions<CveLookupOptions>>().Value.TimeoutSeconds;
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        });
        // QODR-0169 — OSV istemcisi diskte önbellekli (çevrimdışı dayanıklı) sarmalayıcıdır.
        services.AddSingleton<IOsvVulnerabilityClient>(sp =>
            sp.GetRequiredService<IOptions<CveLookupOptions>>().Value.CreateClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient("osv")));
        services.AddHostedService<Worker>();
        services.AddHostedService<ScanWorker>();
        services.AddHostedService<RemediationWorker>();
        services.AddHostedService<WindowsAgentResultConsumer>();
        return services;
    }
}
