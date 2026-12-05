using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Qodrion.Worker;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Git;
using Qodrion.Worker.Messaging;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0160 — Program.cs'in DI bileşimi (eskiden test edilemeyen üst düzey kod) doğrulanır.</summary>
public class WorkerServiceRegistrationTests
{
    [Fact]
    public void AddQodrionWorker_RegistersOptionsHostedServicesAndClients()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMq:Host"] = "broker.example",
            ["RabbitMq:Port"] = "5999",
            ["CveLookup:TimeoutSeconds"] = "7",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddQodrionWorker(configuration);
        using var provider = services.BuildServiceProvider(validateScopes: true);

        var rabbit = provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
        Assert.Equal("broker.example", rabbit.Host);
        Assert.Equal(5999, rabbit.Port);
        Assert.IsType<RabbitMqWindowsAgentBuildPublisher>(provider.GetRequiredService<IWindowsAgentBuildPublisher>());
        Assert.IsType<GitCloneExecutor>(provider.GetRequiredService<IGitCloneExecutor>());
        Assert.IsType<CachingOsvVulnerabilityClient>(provider.GetRequiredService<IOsvVulnerabilityClient>()); // QODR-0169: önbellekli sarmalayıcı

        var hosted = provider.GetServices<IHostedService>().Select(s => s.GetType()).ToList();
        Assert.Contains(typeof(ScanWorker), hosted);
        Assert.Contains(typeof(RemediationWorker), hosted);
        Assert.Contains(typeof(WindowsAgentResultConsumer), hosted);
        Assert.Contains(typeof(Worker), hosted);
    }
}
