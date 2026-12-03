using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Qodrion.WindowsAgent;
using Qodrion.WindowsAgent.Messaging;
using Xunit;

namespace Qodrion.WindowsAgent.Tests;

/// <summary>QODR-0160 — Program.cs'in DI bileşimi doğrulanır.</summary>
public class WindowsAgentServiceRegistrationTests
{
    [Fact]
    public void AddQodrionWindowsAgent_RegistersOptionsAndHostedServices()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMq:Host"] = "broker.example",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddQodrionWindowsAgent(configuration);
        using var provider = services.BuildServiceProvider(validateScopes: true);

        Assert.Equal("broker.example", provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value.Host);
        var hosted = provider.GetServices<IHostedService>().Select(s => s.GetType()).ToList();
        Assert.Contains(typeof(WindowsAgentWorker), hosted);
        Assert.Contains(typeof(HeartbeatPublisher), hosted);
    }
}
