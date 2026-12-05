using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qodrion.Tests.Shared;
using Qodrion.WindowsAgent.Messaging;
using Xunit;

namespace Qodrion.WindowsAgent.Tests;

/// <summary>
/// QODR-0159 — Windows Agent'ın RabbitMQ'ya bağlı BackgroundService'lerinin
/// (build isteği tüketici, heartbeat yayıncısı) GERÇEK bir broker'a karşı
/// testleri. Broker yoksa atlanır (bkz. RabbitMqTestSupport).
/// </summary>
[Collection(RabbitMqCollection.Name)]
public class RabbitMqAgentIntegrationTests
{
    private static IOptions<RabbitMqOptions> BrokerOptions() => Options.Create(new RabbitMqOptions
    {
        Host = RabbitMqTestSupport.Host,
        Port = RabbitMqTestSupport.Port,
        Username = RabbitMqTestSupport.Username,
        Password = RabbitMqTestSupport.Password,
    });

    private static IOptions<RabbitMqOptions> UnreachableBrokerOptions() => Options.Create(new RabbitMqOptions
    {
        Host = "127.0.0.1",
        Port = 1,
    });

    private static async Task<T> WithRunningAsync<T>(BackgroundService service, Func<Task<T>> body)
    {
        await service.StartAsync(CancellationToken.None);
        try
        {
            return await body();
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    private static string CreateProject(bool valid)
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-agent-it-").FullName;
        File.WriteAllText(Path.Combine(dir, "Sample.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir, "Program.cs"),
            valid ? "namespace Sample; public class Calc { public int Add(int a, int b) => a + b; }"
                  : "namespace Sample; public class Calc { public int Add(int a, int b) => a + b }");
        return Path.Combine(dir, "Sample.csproj");
    }

    [RabbitMqFact]
    public async Task WindowsAgentWorker_ValidProject_PublishesSucceededBuildResult()
    {
        await RabbitMqTestSupport.PurgeAsync(
            RabbitMqOptions.WindowsAgentBuildRequestedQueue, RabbitMqOptions.WindowsAgentBuildCompletedQueue);
        var project = CreateProject(valid: true);
        var scanRunId = Guid.NewGuid();
        try
        {
            var completed = await WithRunningAsync(
                new WindowsAgentWorker(BrokerOptions(), new CapturingLogger<WindowsAgentWorker>()), async () =>
                {
                    await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.WindowsAgentBuildRequestedQueue,
                        new WindowsAgentBuildRequested(scanRunId, project));
                    return await RabbitMqTestSupport.WaitForMessageAsync<WindowsAgentBuildCompleted>(
                        RabbitMqOptions.WindowsAgentBuildCompletedQueue, m => m.ScanRunId == scanRunId, TimeSpan.FromMinutes(2));
                });

            Assert.NotNull(completed);
            Assert.Equal("Succeeded", completed!.Status);
            Assert.Equal(0, completed.ErrorCount);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task WindowsAgentWorker_BrokenProject_PublishesFailedWithErrorCount()
    {
        await RabbitMqTestSupport.PurgeAsync(
            RabbitMqOptions.WindowsAgentBuildRequestedQueue, RabbitMqOptions.WindowsAgentBuildCompletedQueue);
        var project = CreateProject(valid: false);
        var scanRunId = Guid.NewGuid();
        try
        {
            var completed = await WithRunningAsync(
                new WindowsAgentWorker(BrokerOptions(), new CapturingLogger<WindowsAgentWorker>()), async () =>
                {
                    await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.WindowsAgentBuildRequestedQueue,
                        new WindowsAgentBuildRequested(scanRunId, project));
                    return await RabbitMqTestSupport.WaitForMessageAsync<WindowsAgentBuildCompleted>(
                        RabbitMqOptions.WindowsAgentBuildCompletedQueue, m => m.ScanRunId == scanRunId, TimeSpan.FromMinutes(2));
                });

            Assert.NotNull(completed);
            Assert.Equal("Failed", completed!.Status);
            Assert.True(completed.ErrorCount > 0);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task WindowsAgentWorker_CarriesTheCorrelationIdIntoTheBuildResult_AndLogsItAsAScope()
    {
        await RabbitMqTestSupport.PurgeAsync(
            RabbitMqOptions.WindowsAgentBuildRequestedQueue, RabbitMqOptions.WindowsAgentBuildCompletedQueue);
        var project = CreateProject(valid: true);
        var scanRunId = Guid.NewGuid();
        var correlationId = "corr-" + Guid.NewGuid().ToString("N");
        var logger = new CapturingLogger<WindowsAgentWorker>();
        try
        {
            var delivery = await WithRunningAsync(new WindowsAgentWorker(BrokerOptions(), logger), async () =>
            {
                await RabbitMqTestSupport.PublishWithHeadersAsync(RabbitMqOptions.WindowsAgentBuildRequestedQueue,
                    new WindowsAgentBuildRequested(scanRunId, project), new Dictionary<string, object?> { ["x-correlation-id"] = correlationId });
                return await RabbitMqTestSupport.WaitForDeliveryAsync<WindowsAgentBuildCompleted>(
                    RabbitMqOptions.WindowsAgentBuildCompletedQueue, m => m.ScanRunId == scanRunId, TimeSpan.FromMinutes(2));
            });

            Assert.NotNull(delivery);
            Assert.Equal(correlationId, delivery!.Value.Headers["x-correlation-id"]);
            Assert.True(logger.HasCorrelationScope("Windows Agent build tamamlandı", correlationId));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task WindowsAgentWorker_MalformedMessage_IsRejectedAndNextMessageStillProcessed()
    {
        await RabbitMqTestSupport.PurgeAsync(
            RabbitMqOptions.WindowsAgentBuildRequestedQueue, RabbitMqOptions.WindowsAgentBuildCompletedQueue);
        var logger = new CapturingLogger<WindowsAgentWorker>();
        var scanRunId = Guid.NewGuid();
        var missingProject = Path.Combine(Path.GetTempPath(), "qodrion-yok-" + Guid.NewGuid(), "Yok.csproj");

        var completed = await WithRunningAsync(new WindowsAgentWorker(BrokerOptions(), logger), async () =>
        {
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.WindowsAgentBuildRequestedQueue, "bozuk {{");
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.WindowsAgentBuildRequestedQueue, "null");
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.WindowsAgentBuildRequestedQueue,
                new WindowsAgentBuildRequested(scanRunId, missingProject));
            return await RabbitMqTestSupport.WaitForMessageAsync<WindowsAgentBuildCompleted>(
                RabbitMqOptions.WindowsAgentBuildCompletedQueue, m => m.ScanRunId == scanRunId, TimeSpan.FromMinutes(2));
        });

        Assert.NotNull(completed);
        Assert.Equal("Failed", completed!.Status);
        Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
    }

    [RabbitMqFact]
    public async Task HeartbeatPublisher_PublishesHeartbeatImmediatelyOnStart()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.WindowsAgentHeartbeatQueue);
        var before = DateTime.UtcNow.AddSeconds(-5);

        var heartbeat = await WithRunningAsync(
            new HeartbeatPublisher(BrokerOptions(), new CapturingLogger<HeartbeatPublisher>()), () =>
                RabbitMqTestSupport.WaitForMessageAsync<WindowsAgentHeartbeat>(
                    RabbitMqOptions.WindowsAgentHeartbeatQueue, _ => true));

        Assert.NotNull(heartbeat);
        Assert.True(heartbeat!.SentAtUtc > before);
    }

    [Fact]
    public async Task BackgroundServices_WhenBrokerUnreachable_LogWarningAndStopCleanly()
    {
        var workerLogger = new CapturingLogger<WindowsAgentWorker>();
        var heartbeatLogger = new CapturingLogger<HeartbeatPublisher>();
        var services = new BackgroundService[]
        {
            new WindowsAgentWorker(UnreachableBrokerOptions(), workerLogger),
            new HeartbeatPublisher(UnreachableBrokerOptions(), heartbeatLogger),
        };

        foreach (var service in services)
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.True(await RabbitMqTestSupport.WaitUntilAsync(() => Task.FromResult(
            workerLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı") &&
            heartbeatLogger.Contains(LogLevel.Warning, "yayınlanamadı")), TimeSpan.FromSeconds(20)));

        foreach (var service in services)
        {
            await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
