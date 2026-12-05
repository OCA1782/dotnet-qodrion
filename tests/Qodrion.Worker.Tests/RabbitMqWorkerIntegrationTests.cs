using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qodrion.Tests.Shared;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Git;
using Qodrion.Worker.Messaging;
using Xunit;
using FingerprintWorker = Qodrion.Worker.Worker;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0159 — Worker'daki RabbitMQ'ya bağlı BackgroundService'lerin (fingerprint,
/// scan, remediation, Windows Agent sonuç consumer'ı) GERÇEK bir broker'a karşı
/// uçtan uca testleri: mesaj yayınlanır, servis tüketir/işler, sonuç mesajı
/// beklenir. Broker yoksa testler atlanır (bkz. RabbitMqTestSupport).
/// </summary>
[Collection(RabbitMqCollection.Name)]
public class RabbitMqWorkerIntegrationTests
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

    private static string CreateSupportedProject(string targetFramework = "net10.0")
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-it-");
        File.WriteAllText(Path.Combine(dir.FullName, "Sample.csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{targetFramework}</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir.FullName, "Settings.cs"), "var key = \"AKIAABCDEFGHIJKLMNOP\";");
        File.WriteAllText(Path.Combine(dir.FullName, "Dockerfile"), "FROM mcr.microsoft.com/dotnet/aspnet:8.0\n");
        return dir.FullName;
    }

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

    private sealed class StubGitCloneExecutor(Func<string, string?, Task<string>> clone) : IGitCloneExecutor
    {
        public Task<string> CloneAsync(string authenticatedUrl, string? gitRef, TimeSpan timeout, CancellationToken cancellationToken) =>
            clone(authenticatedUrl, gitRef);
    }

    private sealed class RecordingBuildPublisher : IWindowsAgentBuildPublisher
    {
        public List<WindowsAgentBuildRequested> Published { get; } = [];

        public Exception? ThrowOnPublish { get; init; }

        public Task PublishAsync(WindowsAgentBuildRequested message, CancellationToken cancellationToken = default)
        {
            if (ThrowOnPublish is not null)
            {
                throw ThrowOnPublish;
            }

            Published.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class EmptyOsvClient : IOsvVulnerabilityClient
    {
        public Task<IReadOnlyDictionary<(string PackageId, string Version), IReadOnlyList<string>>> QueryVulnerabilitiesAsync(
            IReadOnlyCollection<(string PackageId, string Version)> packages, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<(string PackageId, string Version), IReadOnlyList<string>>>(
                new Dictionary<(string PackageId, string Version), IReadOnlyList<string>>());
    }

    private static ScanWorker CreateScanWorker(
        IGitCloneExecutor? git = null,
        IWindowsAgentBuildPublisher? agent = null,
        bool cveLookup = false,
        IOptions<RabbitMqOptions>? options = null,
        CapturingLogger<ScanWorker>? logger = null) =>
        new(options ?? BrokerOptions(),
            Options.Create(new CveLookupOptions { Enabled = cveLookup }),
            new EmptyOsvClient(),
            agent ?? new RecordingBuildPublisher(),
            git ?? new StubGitCloneExecutor((_, _) => throw new InvalidOperationException("clone beklenmiyordu")),
            new Qodrion.Worker.BuildTest.BuildTestRunner(
                new Qodrion.Worker.BuildTest.ProcessExecutor(), Options.Create(new Qodrion.Worker.BuildTest.BuildTestOptions()),
                new CapturingLogger<Qodrion.Worker.BuildTest.BuildTestRunner>()), // varsayılan: Enabled=false → hiçbir şey çalışmaz
            new Qodrion.Worker.Isolation.InProcessAnalyzerExecutor(),
            logger ?? new CapturingLogger<ScanWorker>());

    // ---------------- Fingerprint Worker ----------------

    [RabbitMqFact]
    public async Task FingerprintWorker_LocalPath_PublishesSupportedResult()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ProjectFingerprintCompletedQueue);
        var path = CreateSupportedProject();
        var projectId = Guid.NewGuid();
        try
        {
            var worker = new FingerprintWorker(BrokerOptions(), new StubGitCloneExecutor((_, _) => throw new InvalidOperationException()), new CapturingLogger<FingerprintWorker>());
            var completed = await WithRunningAsync(worker, async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintQueue,
                    new ProjectFingerprintRequested(projectId, path, []));
                return await RabbitMqTestSupport.WaitForMessageAsync<ProjectFingerprintCompleted>(
                    RabbitMqOptions.ProjectFingerprintCompletedQueue, m => m.ProjectId == projectId);
            });

            Assert.NotNull(completed);
            Assert.True(completed!.Supported);
            Assert.False(string.IsNullOrEmpty(completed.TechStackJson));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task FingerprintWorker_UnsupportedPath_PublishesUnsupportedResultWithReason()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ProjectFingerprintCompletedQueue);
        var emptyDir = Directory.CreateTempSubdirectory("qodrion-it-empty-").FullName;
        var projectId = Guid.NewGuid();
        try
        {
            var worker = new FingerprintWorker(BrokerOptions(), new StubGitCloneExecutor((_, _) => throw new InvalidOperationException()), new CapturingLogger<FingerprintWorker>());
            var completed = await WithRunningAsync(worker, async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintQueue,
                    new ProjectFingerprintRequested(projectId, emptyDir, []));
                return await RabbitMqTestSupport.WaitForMessageAsync<ProjectFingerprintCompleted>(
                    RabbitMqOptions.ProjectFingerprintCompletedQueue, m => m.ProjectId == projectId);
            });

            Assert.NotNull(completed);
            Assert.False(completed!.Supported);
            Assert.False(string.IsNullOrEmpty(completed.Reason));
        }
        finally
        {
            Directory.Delete(emptyDir, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task FingerprintWorker_GitUrl_ClonesScansAndDeletesTempClone()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ProjectFingerprintCompletedQueue);
        var cloneDir = CreateSupportedProject();
        var projectId = Guid.NewGuid();
        string? seenRef = null;
        var worker = new FingerprintWorker(BrokerOptions(),
            new StubGitCloneExecutor((_, gitRef) => { seenRef = gitRef; return Task.FromResult(cloneDir); }),
            new CapturingLogger<FingerprintWorker>());

        var completed = await WithRunningAsync(worker, async () =>
        {
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintQueue,
                new ProjectFingerprintRequested(projectId, "ignored", [], "https://example.invalid/repo.git", "main"));
            return await RabbitMqTestSupport.WaitForMessageAsync<ProjectFingerprintCompleted>(
                RabbitMqOptions.ProjectFingerprintCompletedQueue, m => m.ProjectId == projectId);
        });

        Assert.NotNull(completed);
        Assert.True(completed!.Supported);
        Assert.Equal("main", seenRef);
        Assert.True(await RabbitMqTestSupport.WaitUntilAsync(() => Task.FromResult(!Directory.Exists(cloneDir))),
            "Geçici clone klasörü işlem sonunda silinmeliydi.");
    }

    [RabbitMqFact]
    public async Task FingerprintWorker_GitCloneFails_PublishesUnsupportedWithCloneReason()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ProjectFingerprintCompletedQueue);
        var projectId = Guid.NewGuid();
        var worker = new FingerprintWorker(BrokerOptions(),
            new StubGitCloneExecutor((_, _) => throw new GitCloneException("erişim reddedildi")),
            new CapturingLogger<FingerprintWorker>());

        var completed = await WithRunningAsync(worker, async () =>
        {
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintQueue,
                new ProjectFingerprintRequested(projectId, "ignored", [], "https://example.invalid/repo.git"));
            return await RabbitMqTestSupport.WaitForMessageAsync<ProjectFingerprintCompleted>(
                RabbitMqOptions.ProjectFingerprintCompletedQueue, m => m.ProjectId == projectId);
        });

        Assert.NotNull(completed);
        Assert.False(completed!.Supported);
        Assert.Contains("erişim reddedildi", completed.Reason);
    }

    [RabbitMqFact]
    public async Task FingerprintWorker_MalformedMessage_IsRejectedAndNextMessageStillProcessed()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ProjectFingerprintCompletedQueue);
        var path = CreateSupportedProject();
        var projectId = Guid.NewGuid();
        var logger = new CapturingLogger<FingerprintWorker>();
        try
        {
            var worker = new FingerprintWorker(BrokerOptions(), new StubGitCloneExecutor((_, _) => throw new InvalidOperationException()), logger);
            var completed = await WithRunningAsync(worker, async () =>
            {
                await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.ProjectFingerprintQueue, "bu json degil {{{");
                await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.ProjectFingerprintQueue, "null");
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ProjectFingerprintQueue,
                    new ProjectFingerprintRequested(projectId, path, []));
                return await RabbitMqTestSupport.WaitForMessageAsync<ProjectFingerprintCompleted>(
                    RabbitMqOptions.ProjectFingerprintCompletedQueue, m => m.ProjectId == projectId);
            });

            Assert.NotNull(completed);
            Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    // ---------------- ScanWorker ----------------

    [RabbitMqFact]
    public async Task ScanWorker_SupportedProject_PublishesCompletedWithFindingsAndFileHashes()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var path = CreateSupportedProject();
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);
        try
        {
            var completed = await WithRunningAsync(CreateScanWorker(), async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
                return await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
            });

            Assert.NotNull(completed);
            Assert.Equal("Completed", completed!.Status);
            Assert.Contains(completed.Findings, f => f.RuleId == "QD-DOTNET-SEC-001");
            Assert.False(string.IsNullOrEmpty(completed.FileHashesJson));
            Assert.False(string.IsNullOrEmpty(completed.TechStackJson));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task ScanWorker_WithCveLookupEnabled_StillCompletesScan()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var path = CreateSupportedProject();
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);
        try
        {
            var completed = await WithRunningAsync(CreateScanWorker(cveLookup: true), async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
                return await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
            });

            Assert.NotNull(completed);
            Assert.Equal("Completed", completed!.Status);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task ScanWorker_UnsupportedProject_PublishesFailed()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var emptyDir = Directory.CreateTempSubdirectory("qodrion-it-empty-").FullName;
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), emptyDir, []);
        try
        {
            var completed = await WithRunningAsync(CreateScanWorker(), async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
                return await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
            });

            Assert.NotNull(completed);
            Assert.Equal("Failed", completed!.Status);
            Assert.False(string.IsNullOrEmpty(completed.Reason));
        }
        finally
        {
            Directory.Delete(emptyDir, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task ScanWorker_GitUrl_ScansCloneAndDeletesItWithoutTriggeringWindowsAgent()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var cloneDir = CreateSupportedProject("net472");
        var agent = new RecordingBuildPublisher();
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "ignored", [],
            TimeoutSeconds: 200, GitUrl: "https://example.invalid/repo.git", GitRef: "dev");
        var git = new StubGitCloneExecutor((_, _) => Task.FromResult(cloneDir));

        var completed = await WithRunningAsync(CreateScanWorker(git, agent), async () =>
        {
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
            return await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
        });

        Assert.NotNull(completed);
        Assert.Equal("Completed", completed!.Status);
        Assert.True(await RabbitMqTestSupport.WaitUntilAsync(() => Task.FromResult(!Directory.Exists(cloneDir))));
        Assert.Empty(agent.Published);
    }

    [RabbitMqFact]
    public async Task ScanWorker_GitCloneFails_PublishesFailedWithReason()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), "ignored", [],
            GitUrl: "https://example.invalid/repo.git");
        var git = new StubGitCloneExecutor((_, _) => throw new GitCloneException("repo bulunamadı"));

        var completed = await WithRunningAsync(CreateScanWorker(git), async () =>
        {
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
            return await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
        });

        Assert.NotNull(completed);
        Assert.Equal("Failed", completed!.Status);
        Assert.Contains("repo bulunamadı", completed.Reason);
    }

    [RabbitMqFact]
    public async Task ScanWorker_SupportedButLegacyFramework_TriggersWindowsAgentBuild()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var path = CreateSupportedProject("net472");
        var agent = new RecordingBuildPublisher();
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);
        try
        {
            await WithRunningAsync(CreateScanWorker(agent: agent), async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
                var completed = await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
                Assert.NotNull(completed);
                Assert.True(await RabbitMqTestSupport.WaitUntilAsync(() => Task.FromResult(agent.Published.Count == 1)));
                return 0;
            });

            Assert.Equal(request.ScanRunId, agent.Published.Single().ScanRunId);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task ScanWorker_WindowsAgentPublisherThrows_IsSwallowedAndLogged()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var path = CreateSupportedProject("net472");
        var logger = new CapturingLogger<ScanWorker>();
        var agent = new RecordingBuildPublisher { ThrowOnPublish = new InvalidOperationException("agent yok") };
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);
        try
        {
            var completed = await WithRunningAsync(CreateScanWorker(agent: agent, logger: logger), async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
                var message = await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
                Assert.True(await RabbitMqTestSupport.WaitUntilAsync(
                    () => Task.FromResult(logger.Contains(LogLevel.Warning, "ana scan akışı etkilenmedi"))));
                return message;
            });

            Assert.NotNull(completed);
            Assert.Equal("Completed", completed!.Status);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task ScanWorker_MalformedMessage_IsRejectedAndNextMessageStillProcessed()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var path = CreateSupportedProject();
        var logger = new CapturingLogger<ScanWorker>();
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);
        try
        {
            var completed = await WithRunningAsync(CreateScanWorker(logger: logger), async () =>
            {
                await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.ScanRequestedQueue, "bozuk {{");
                await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.ScanRequestedQueue, "null");
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request);
                return await RabbitMqTestSupport.WaitForMessageAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
            });

            Assert.NotNull(completed);
            Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    // ---------------- RemediationWorker ----------------

    [RabbitMqFact]
    public async Task RemediationWorker_DryRunRequest_PublishesCompletedResult()
    {
        await RabbitMqTestSupport.PurgeAsync(
            RabbitMqOptions.RemediationDryRunRequestedQueue, RabbitMqOptions.RemediationDryRunCompletedQueue);
        var path = Directory.CreateTempSubdirectory("qodrion-it-rem-").FullName;
        File.WriteAllText(Path.Combine(path, "Dockerfile"), "FROM mcr.microsoft.com/dotnet/aspnet:8.0\nCOPY . .\n");
        var request = new RemediationDryRunRequested(Guid.NewGuid(), path,
            [new RemediationFindingInfo(Guid.NewGuid(), "QD-DOCKER-SEC-001", "DockerfileUser", "Dockerfile", 1, 1)]);
        try
        {
            var worker = new RemediationWorker(BrokerOptions(), new Qodrion.Worker.Remediation.NoBuildVerifier(), new CapturingLogger<RemediationWorker>());
            var completed = await WithRunningAsync(worker, async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.RemediationDryRunRequestedQueue, request);
                return await RabbitMqTestSupport.WaitForMessageAsync<RemediationDryRunCompleted>(
                    RabbitMqOptions.RemediationDryRunCompletedQueue, m => m.PatchRunId == request.PatchRunId);
            });

            Assert.NotNull(completed);
            Assert.Equal("DryRunSucceeded", completed!.Status);
            Assert.Contains("USER", completed.DiffText);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    // ---------------- QODR-0178: korelasyon kimliği Worker'dan sonuç mesajına taşınır ----------------

    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    private static Dictionary<string, object?> CorrelationHeaders(string id) =>
        new() { ["x-correlation-id"] = id, ["traceparent"] = TraceParent };

    [RabbitMqFact]
    public async Task ScanWorker_CarriesTheRequestsCorrelationIdIntoTheCompletedMessage_AndLogsItAsAScope()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var path = CreateSupportedProject();
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);
        var logger = new CapturingLogger<ScanWorker>();
        var correlationId = "corr-" + Guid.NewGuid().ToString("N");
        // Üretimde OpenTelemetry bir dinleyici ekler; testte aynısı için (dinleyici yoksa span/traceparent üretilmez).
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == WorkerTelemetry.ActivitySourceName,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllData,
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
        try
        {
            var delivery = await WithRunningAsync(CreateScanWorker(logger: logger), async () =>
            {
                await RabbitMqTestSupport.PublishWithHeadersAsync(RabbitMqOptions.ScanRequestedQueue, request, CorrelationHeaders(correlationId));
                return await RabbitMqTestSupport.WaitForDeliveryAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
            });

            Assert.NotNull(delivery);
            Assert.Equal(correlationId, delivery!.Value.Headers["x-correlation-id"]);       // sonuç mesajı AYNI kimliği taşır
            Assert.NotNull(delivery.Value.Headers["traceparent"]);                          // iz yayılır
            Assert.Contains("0af7651916cd43dd8448eb211c80319c", delivery.Value.Headers["traceparent"]!); // yayıncıyla aynı trace id
            Assert.True(logger.HasCorrelationScope("Scan tamamlandı", correlationId));     // Worker logu kimlikle aranabilir
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task ScanWorker_WithoutACorrelationHeader_StillWorks_AndTheResultHasNone()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ScanRequestedQueue, RabbitMqOptions.ScanCompletedQueue);
        var path = CreateSupportedProject();
        var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);
        try
        {
            var delivery = await WithRunningAsync(CreateScanWorker(), async () =>
            {
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.ScanRequestedQueue, request); // eski API/başlıksız mesaj
                return await RabbitMqTestSupport.WaitForDeliveryAsync<ScanCompleted>(
                    RabbitMqOptions.ScanCompletedQueue, m => m.ScanRunId == request.ScanRunId);
            });

            Assert.NotNull(delivery);
            Assert.False(delivery!.Value.Headers.ContainsKey("x-correlation-id"));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task FingerprintWorker_CarriesTheCorrelationIdIntoTheCompletedMessage()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.ProjectFingerprintQueue, RabbitMqOptions.ProjectFingerprintCompletedQueue);
        var path = CreateSupportedProject();
        var projectId = Guid.NewGuid();
        var correlationId = "corr-" + Guid.NewGuid().ToString("N");
        var logger = new CapturingLogger<FingerprintWorker>();
        try
        {
            var worker = new FingerprintWorker(BrokerOptions(), new StubGitCloneExecutor((_, _) => throw new InvalidOperationException()), logger);
            var delivery = await WithRunningAsync(worker, async () =>
            {
                await RabbitMqTestSupport.PublishWithHeadersAsync(
                    RabbitMqOptions.ProjectFingerprintQueue, new ProjectFingerprintRequested(projectId, path, []), CorrelationHeaders(correlationId));
                return await RabbitMqTestSupport.WaitForDeliveryAsync<ProjectFingerprintCompleted>(
                    RabbitMqOptions.ProjectFingerprintCompletedQueue, m => m.ProjectId == projectId);
            });

            Assert.Equal(correlationId, delivery!.Value.Headers["x-correlation-id"]);
            Assert.True(logger.HasCorrelationScope("Fingerprint tamamlandı", correlationId));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task RemediationWorker_CarriesTheCorrelationIdIntoTheCompletedMessage()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.RemediationDryRunRequestedQueue, RabbitMqOptions.RemediationDryRunCompletedQueue);
        var path = Directory.CreateTempSubdirectory("qodrion-it-rem-").FullName;
        File.WriteAllText(Path.Combine(path, "Dockerfile"), "FROM mcr.microsoft.com/dotnet/aspnet:8.0\nCOPY . .\n");
        var request = new RemediationDryRunRequested(Guid.NewGuid(), path,
            [new RemediationFindingInfo(Guid.NewGuid(), "QD-DOCKER-SEC-001", "DockerfileUser", "Dockerfile", 1, 1)]);
        var correlationId = "corr-" + Guid.NewGuid().ToString("N");
        var logger = new CapturingLogger<RemediationWorker>();
        try
        {
            var worker = new RemediationWorker(BrokerOptions(), new Qodrion.Worker.Remediation.NoBuildVerifier(), logger);
            var delivery = await WithRunningAsync(worker, async () =>
            {
                await RabbitMqTestSupport.PublishWithHeadersAsync(RabbitMqOptions.RemediationDryRunRequestedQueue, request, CorrelationHeaders(correlationId));
                return await RabbitMqTestSupport.WaitForDeliveryAsync<RemediationDryRunCompleted>(
                    RabbitMqOptions.RemediationDryRunCompletedQueue, m => m.PatchRunId == request.PatchRunId);
            });

            Assert.Equal(correlationId, delivery!.Value.Headers["x-correlation-id"]);
            Assert.True(logger.HasCorrelationScope("dry-run tamamlandı", correlationId));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [RabbitMqFact]
    public async Task RemediationWorker_MalformedMessage_IsRejectedAndNextMessageStillProcessed()
    {
        await RabbitMqTestSupport.PurgeAsync(
            RabbitMqOptions.RemediationDryRunRequestedQueue, RabbitMqOptions.RemediationDryRunCompletedQueue);
        var path = Directory.CreateTempSubdirectory("qodrion-it-rem-").FullName;
        File.WriteAllText(Path.Combine(path, "Dockerfile"), "FROM mcr.microsoft.com/dotnet/aspnet:8.0\n");
        var logger = new CapturingLogger<RemediationWorker>();
        var request = new RemediationDryRunRequested(Guid.NewGuid(), path,
            [new RemediationFindingInfo(Guid.NewGuid(), "QD-DOCKER-SEC-001", "DockerfileUser", "Dockerfile", 1, 1)]);
        try
        {
            var completed = await WithRunningAsync(new RemediationWorker(BrokerOptions(), new Qodrion.Worker.Remediation.NoBuildVerifier(), logger), async () =>
            {
                await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.RemediationDryRunRequestedQueue, "bozuk {{");
                await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.RemediationDryRunRequestedQueue, "null");
                await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.RemediationDryRunRequestedQueue, request);
                return await RabbitMqTestSupport.WaitForMessageAsync<RemediationDryRunCompleted>(
                    RabbitMqOptions.RemediationDryRunCompletedQueue, m => m.PatchRunId == request.PatchRunId);
            });

            Assert.NotNull(completed);
            Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    // ---------------- WindowsAgentResultConsumer ----------------

    [RabbitMqFact]
    public async Task WindowsAgentResultConsumer_ConsumesAndLogsBuildResult_AndRejectsMalformed()
    {
        await RabbitMqTestSupport.PurgeAsync(RabbitMqOptions.WindowsAgentBuildCompletedQueue);
        var logger = new CapturingLogger<WindowsAgentResultConsumer>();
        var scanRunId = Guid.NewGuid();

        await WithRunningAsync(new WindowsAgentResultConsumer(BrokerOptions(), logger), async () =>
        {
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.WindowsAgentBuildCompletedQueue, "bozuk {{");
            await RabbitMqTestSupport.PublishRawAsync(RabbitMqOptions.WindowsAgentBuildCompletedQueue, "null");
            await RabbitMqTestSupport.PublishJsonAsync(RabbitMqOptions.WindowsAgentBuildCompletedQueue,
                new WindowsAgentBuildCompleted(scanRunId, "Succeeded", 0, null));

            Assert.True(await RabbitMqTestSupport.WaitUntilAsync(
                () => Task.FromResult(logger.Contains(LogLevel.Information, scanRunId.ToString()))));
            Assert.True(logger.Contains(LogLevel.Error, "işlenemedi"));
            return 0;
        });
    }

    // ---------------- Broker erişilemezken dayanıklılık ----------------

    [Fact]
    public async Task AllBackgroundServices_WhenBrokerUnreachable_LogWarningAndStopCleanly()
    {
        var fingerprintLogger = new CapturingLogger<FingerprintWorker>();
        var scanLogger = new CapturingLogger<ScanWorker>();
        var remediationLogger = new CapturingLogger<RemediationWorker>();
        var consumerLogger = new CapturingLogger<WindowsAgentResultConsumer>();

        var services = new BackgroundService[]
        {
            new FingerprintWorker(UnreachableBrokerOptions(), new StubGitCloneExecutor((_, _) => throw new InvalidOperationException()), fingerprintLogger),
            CreateScanWorker(options: UnreachableBrokerOptions(), logger: scanLogger),
            new RemediationWorker(UnreachableBrokerOptions(), new Qodrion.Worker.Remediation.NoBuildVerifier(), remediationLogger),
            new WindowsAgentResultConsumer(UnreachableBrokerOptions(), consumerLogger),
        };

        foreach (var service in services)
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.True(await RabbitMqTestSupport.WaitUntilAsync(() => Task.FromResult(
            fingerprintLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı") &&
            scanLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı") &&
            remediationLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı") &&
            consumerLogger.Contains(LogLevel.Warning, "bağlantısı kurulamadı")), TimeSpan.FromSeconds(20)));

        foreach (var service in services)
        {
            await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
