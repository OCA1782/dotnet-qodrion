using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Qodrion.Worker.Messaging;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0057 kabul kriteri 2: "Agent bağlı değilken (veya yanıt
/// vermezken) mevcut static analiz akışı hatasız çalışmaya devam eder."
/// Bu davranışın mekanizması — best-effort publish, asla exception
/// fırlatmaz — burada doğrudan doğrulanır (RabbitMQ'ya erişilemeyen bir
/// host ile, `RabbitMqScanRequestPublisher`/`RabbitMqRemediationDryRunPublisher`
/// ile aynı desen).
/// </summary>
public class RabbitMqWindowsAgentBuildPublisherTests
{
    [Fact]
    public async Task PublishAsync_UnreachableRabbitMq_DoesNotThrow()
    {
        var options = Options.Create(new RabbitMqOptions { Host = "unreachable-host-for-test.invalid", Port = 5672 });
        var publisher = new RabbitMqWindowsAgentBuildPublisher(options, NullLogger<RabbitMqWindowsAgentBuildPublisher>.Instance);

        var exception = await Record.ExceptionAsync(() =>
            publisher.PublishAsync(new WindowsAgentBuildRequested(Guid.NewGuid(), @"C:\fake\legacy-project")));

        Assert.Null(exception);
    }
}
