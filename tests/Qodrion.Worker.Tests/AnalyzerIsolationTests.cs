using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Qodrion.Tests.Shared;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Qodrion.Worker.Isolation;
using Qodrion.Worker.Orchestration;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0168 — analyzer child-process izolasyonu. GERÇEK çocuk süreçler (<c>dotnet Qodrion.Worker.dll --run-analyzer</c>): kasıtlı çöken (StackOverflow),
/// sonsuz döngülü, bellek şişiren, çıktı seli üreten ve istisna fırlatan test analyzer'ları Worker'ı (bu test sürecini) düşürmez.
/// </summary>
[Collection("AnalyzerIsolation")] // süreç-genel ortam değişkeni değiştirir (sır sızıntısı testi) → seri
public class AnalyzerIsolationTests
{
    private static readonly ProjectTechStack Tech = new(false, true, false, false, false, "dotnet");

    private static AnalyzerContext Context(string root) => new(root, Tech, ["bin", "obj"]);

    private static ChildProcessAnalyzerExecutor Executor(Action<AnalyzerIsolationOptions>? configure = null)
    {
        var options = new AnalyzerIsolationOptions { AnalyzerTimeoutSeconds = 60 };
        configure?.Invoke(options);
        return new ChildProcessAnalyzerExecutor(
            Options.Create(options), Options.Create(new CveLookupOptions()), new CapturingLogger<ChildProcessAnalyzerExecutor>());
    }

    private static string TempDir() => Directory.CreateTempSubdirectory("qodrion-iso-").FullName;

    // ------------------------------------------------------------------ test analyzer'ları (child'da yüklenir: parametresiz kurucu şart)

    public abstract class FakeAnalyzer : IAnalyzer
    {
        public virtual string Name => GetType().Name;
        public string Version => "1.0.0";
        public bool CanAnalyze(ProjectTechStack techStack) => true;
        public abstract Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken);

        protected static Finding F(string title) => new("QD-TEST-001", title, FindingCategory.Security, Severity.High, Confidence.High, "a.cs", 1, 1, "t", null, "Fake", "1", null);
    }

    public class OkAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Finding>>([F($"root={Path.GetFileName(context.RootPath.TrimEnd('/', '\\'))}")]);
    }

    public class SecondOkAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Finding>>([F("second")]);
    }

    public class ThrowingAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("gizli yol C:\\secret\\x.cs ve yığın izi sızmamalı");
    }

    public class StackOverflowAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
        {
            Recurse(1);
            return Task.FromResult<IReadOnlyList<Finding>>([]);
        }

        private static int Recurse(int n) => n + Recurse(n + 1);
    }

    public class InfiniteLoopAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
        {
            while (true)
            {
                Thread.SpinWait(1000); // iptal belirtecini bilerek yok sayar
            }
        }
    }

    public class ManagedMemoryHogAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
        {
            var hold = new List<byte[]>();
            while (true)
            {
                var block = new byte[16 * 1024 * 1024];
                Array.Fill(block, (byte)1);
                hold.Add(block);
            }
        }
    }

    public class NativeMemoryHogAnalyzer : FakeAnalyzer
    {
        public override async Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
        {
            for (var i = 0; i < 100; i++)
            {
                var size = 32 * 1024 * 1024;
                var ptr = Marshal.AllocHGlobal(size);
                for (var offset = 0; offset < size; offset += 4096)
                {
                    Marshal.WriteByte(ptr, offset, 1); // sayfaları gerçekten dokun → çalışma kümesi büyür
                }

                await Task.Delay(50, CancellationToken.None);
            }

            return [];
        }
    }

    public class OutputFloodAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Finding>>(Enumerable.Range(0, 400).Select(i => F(new string('x', 10_000))).ToList());
    }

    public class EnvProbeAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Finding>>(
            [
                F("rabbit=" + (Environment.GetEnvironmentVariable("RabbitMq__Password") ?? "absent")),
                F("probe=" + (Environment.GetEnvironmentVariable("QODRION_ISO_PROBE") ?? "absent")),
            ]);
    }

    public class NeedsArgsAnalyzer(string required) : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Finding>>([F("in-process " + required)]);
    }

    // ------------------------------------------------------------------ başarılı yol

    [Fact]
    public async Task ChildProcess_RunsTheAnalyzer_AndReturnsItsFindings()
    {
        var root = TempDir();
        try
        {
            var result = await Executor().RunAsync(new OkAnalyzer(), Context(root), CancellationToken.None);

            Assert.Null(result.Failure);
            var finding = Assert.Single(result.Findings!);
            Assert.Equal($"root={Path.GetFileName(root)}", finding.Title);
            Assert.Equal(FindingCategory.Security, finding.Category);
            Assert.Equal(Severity.High, finding.Severity);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ------------------------------------------------------------------ arızalar Worker'ı düşürmez

    [Fact]
    public async Task ManagedException_BecomesAFailure_WithoutLeakingMessageOrStack()
    {
        var result = await Executor().RunAsync(new ThrowingAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);

        Assert.Null(result.Findings);
        Assert.Equal(AnalyzerFailureKinds.Exception, result.Failure!.Kind);
        Assert.Equal("InvalidOperationException", result.Failure.Message); // yalnızca tür
        Assert.DoesNotContain("secret", result.Failure.Message);
    }

    [Fact]
    public async Task StackOverflow_KillsOnlyTheChild_NotTheWorker()
    {
        var result = await Executor().RunAsync(new StackOverflowAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);

        // Bu satıra ulaşılabilmesi, StackOverflow'un test (Worker) sürecini düşürmediğinin kanıtıdır.
        Assert.Equal(AnalyzerFailureKinds.Crashed, result.Failure!.Kind);
        Assert.Contains("çıkış kodu", result.Failure.Message);
    }

    [Fact]
    public async Task InfiniteLoop_IsStoppedByTheTimeout_AndTheProcessTreeIsKilled()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var result = await Executor(o => o.AnalyzerTimeoutSeconds = 3).RunAsync(new InfiniteLoopAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);

        Assert.Equal(AnalyzerFailureKinds.TimedOut, result.Failure!.Kind);
        Assert.Contains("3 saniyede", result.Failure.Message);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), sw.Elapsed.ToString());
    }

    [Fact]
    public async Task ManagedMemoryExhaustion_IsContainedByTheHeapLimit()
    {
        var result = await Executor(o => { o.MaxMemoryMb = 128; o.WorkingSetSlackMb = 4096; }).RunAsync(new ManagedMemoryHogAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);

        Assert.NotNull(result.Failure);
        Assert.Contains(result.Failure!.Kind, new[] { AnalyzerFailureKinds.OutOfMemory, AnalyzerFailureKinds.Crashed });
    }

    [Fact]
    public async Task NativeMemoryGrowth_IsKilledByTheWorkingSetMonitor()
    {
        var result = await Executor(o => { o.MaxMemoryMb = 192; o.WorkingSetSlackMb = 0; }).RunAsync(new NativeMemoryHogAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);

        Assert.Equal(AnalyzerFailureKinds.OutOfMemory, result.Failure!.Kind);
        Assert.Contains("192 MB", result.Failure.Message);
    }

    [Fact]
    public async Task OutputFlood_IsCutOff_AndReportedAsInvalidOutput()
    {
        var result = await Executor(o => o.MaxOutputMb = 1).RunAsync(new OutputFloodAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);

        Assert.Equal(AnalyzerFailureKinds.InvalidOutput, result.Failure!.Kind);
        Assert.Contains("1 MB", result.Failure.Message);
    }

    [Fact]
    public async Task ScanCancellation_KillsTheChild_AndPropagatesAsCancellation()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Executor().RunAsync(new InfiniteLoopAnalyzer(), Context(Path.GetTempPath()), cts.Token));
    }

    // ------------------------------------------------------------------ gizlilik

    [Fact]
    public async Task ChildEnvironment_DoesNotContainWorkerSecrets()
    {
        Environment.SetEnvironmentVariable("RabbitMq__Password", "super-secret");
        Environment.SetEnvironmentVariable("QODRION_ISO_PROBE", "leak-me");
        try
        {
            var result = await Executor().RunAsync(new EnvProbeAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);

            Assert.Null(result.Failure);
            Assert.Equal(["rabbit=absent", "probe=absent"], result.Findings!.Select(f => f.Title));
        }
        finally
        {
            Environment.SetEnvironmentVariable("RabbitMq__Password", null);
            Environment.SetEnvironmentVariable("QODRION_ISO_PROBE", null);
        }
    }

    // ------------------------------------------------------------------ orkestratör

    [Fact]
    public async Task Orchestrator_ACrashingAnalyzerDoesNotStopTheOthers_AndTheScanIsPartial()
    {
        var root = TempDir();
        File.WriteAllText(Path.Combine(root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
        try
        {
            var result = await ScanOrchestrator.RunAsync(
                root, [], [new OkAnalyzer(), new StackOverflowAnalyzer(), new SecondOkAnalyzer()], executor: Executor());

            Assert.True(result.Supported);
            Assert.Equal(["second", $"root={Path.GetFileName(root)}"], result.Findings.Select(f => f.Title).Order().Reverse());
            Assert.Equal(["StackOverflowAnalyzer"], result.FailedAnalyzers);
            Assert.Equal(AnalyzerFailureKinds.Crashed, Assert.Single(result.Failures!).Kind);
            Assert.Equal("PartialCompleted", ScanWorker.DetermineStatus(result));
            Assert.Equal("Başarısız analyzer: StackOverflowAnalyzer (Crashed).", ScanWorker.SummarizeFailures(result));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Orchestrator_ATimedOutAnalyzer_IsAFailureNotAScanTimeout()
    {
        var root = TempDir();
        File.WriteAllText(Path.Combine(root, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
        try
        {
            var result = await ScanOrchestrator.RunAsync(
                root, [], [new InfiniteLoopAnalyzer(), new OkAnalyzer()], executor: Executor(o => o.AnalyzerTimeoutSeconds = 3));

            Assert.Equal(["InfiniteLoopAnalyzer"], result.FailedAnalyzers);
            Assert.Single(result.Findings);
            Assert.Equal(AnalyzerFailureKinds.TimedOut, result.Failures![0].Kind);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task AnalyzerWithoutAParameterlessConstructor_FallsBackToInProcess()
    {
        var result = await Executor().RunAsync(new NeedsArgsAnalyzer("x"), Context(Path.GetTempPath()), CancellationToken.None);

        Assert.Null(result.Failure);
        Assert.Equal("in-process x", Assert.Single(result.Findings!).Title);
    }

    // ------------------------------------------------------------------ MEVCUT sonuçlar değişmez: gerçek analyzer'lar, in-process ↔ child-process

    [Fact]
    public async Task DefaultAnalyzers_ProduceIdenticalFindings_InProcessAndIsolated()
    {
        var root = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(root, "App.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net6.0</TargetFramework></PropertyGroup>" +
                "<ItemGroup><PackageReference Include=\"Newtonsoft.Json\" Version=\"9.0.1\" /></ItemGroup></Project>");
            File.WriteAllText(Path.Combine(root, "Program.cs"),
                "using System.Security.Cryptography;\nclass P { void M() { var h = MD5.Create(); var s = \"password=Sup3rSecret!\"; try { } catch { } } }\n");
            File.WriteAllText(Path.Combine(root, "Dockerfile"), "FROM mcr.microsoft.com/dotnet/sdk:6.0\nUSER root\nADD . /app\n");
            File.WriteAllText(Path.Combine(root, "appsettings.json"), "{ \"ConnectionStrings\": { \"Db\": \"Server=db;User Id=sa;Password=Pw0rd!xyz;\" } }");

            var inProcess = await ScanOrchestrator.RunAsync(root, [], executor: new InProcessAnalyzerExecutor());
            var isolated = await ScanOrchestrator.RunAsync(root, [], executor: Executor());

            Assert.Empty(isolated.FailedAnalyzers);
            Assert.NotEmpty(inProcess.Findings);
            Assert.Equal(Normalize(inProcess), Normalize(isolated));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static List<string> Normalize(ScanOrchestrationResult r) => r.Findings
        .Select(f => $"{f.RuleId}|{f.Title}|{f.Category}|{f.Severity}|{f.Confidence}|{f.FilePath}|{f.LineStart}|{f.LineEnd}|{f.EvidenceType}|{f.EvidenceHash}|{f.AnalyzerName}|{f.AnalyzerVersion}|{f.RemediationHint}")
        .Order(StringComparer.Ordinal)
        .ToList();

    // ------------------------------------------------------------------ child host + yapılandırma

    [Fact]
    public async Task ChildHost_RejectsGarbageInput_WithoutThrowing()
    {
        var output = new StringWriter();

        Assert.Equal(AnalyzerChildHost.ExitInvalidRequest, await AnalyzerChildHost.RunAsync(new StringReader("not json"), output));
        Assert.Equal(AnalyzerChildHost.ExitInvalidRequest, await AnalyzerChildHost.RunAsync(new StringReader("null"), output));
    }

    [Fact]
    public async Task ChildHost_UnknownAnalyzerType_IsAnInvalidRequest()
    {
        var request = System.Text.Json.JsonSerializer.Serialize(new AnalyzerChildRequest(
            typeof(AnalyzerIsolationTests).Assembly.Location, "No.Such.Type", false, 10, Path.GetTempPath(), Tech, [], null));
        var output = new StringWriter();

        var exit = await AnalyzerChildHost.RunAsync(new StringReader(request), output);

        Assert.Equal(AnalyzerChildHost.ExitInvalidRequest, exit);
        Assert.Contains("analyzer yaratılamadı", System.Text.Json.JsonSerializer.Deserialize<AnalyzerChildResponse>(output.ToString())!.Error); // JSON ASCII-dışı karakterleri kaçırır
    }

    [Fact]
    public async Task ChildHost_ManagedExceptionExitsWithCode3_AndOnlyTheTypeIsReported()
    {
        var request = System.Text.Json.JsonSerializer.Serialize(new AnalyzerChildRequest(
            typeof(ThrowingAnalyzer).Assembly.Location, typeof(ThrowingAnalyzer).FullName!, false, 10, Path.GetTempPath(), Tech, [], null));
        var output = new StringWriter();

        var exit = await AnalyzerChildHost.RunAsync(new StringReader(request), output);

        Assert.Equal(AnalyzerChildHost.ExitAnalyzerException, exit);
        Assert.Contains("InvalidOperationException", output.ToString());
        Assert.DoesNotContain("secret", output.ToString());
    }

    [Fact]
    public async Task ChildHost_RebuildsTheNuGetAnalyzer_WithoutLiveLookupByDefault()
    {
        var request = new AnalyzerChildRequest(typeof(NuGetDependencyAnalyzer).Assembly.Location, typeof(NuGetDependencyAnalyzer).FullName!, false, 10, Path.GetTempPath(), Tech, [], null);

        Assert.IsType<NuGetDependencyAnalyzer>(AnalyzerChildHost.CreateAnalyzer(request));
        Assert.True(((NuGetDependencyAnalyzer)AnalyzerChildHost.CreateAnalyzer(request with { LiveCveLookup = true })).LiveLookupEnabled);
        Assert.False(((NuGetDependencyAnalyzer)AnalyzerChildHost.CreateAnalyzer(request)).LiveLookupEnabled);
    }

    [Fact]
    public void Options_HaveSafeDefaults_AndTheContainerRegistersTheMatchingExecutor()
    {
        var defaults = new AnalyzerIsolationOptions();
        Assert.True(defaults.Enabled);
        Assert.Equal(300, defaults.AnalyzerTimeoutSeconds);
        Assert.Equal(1024, defaults.MaxMemoryMb);

        IAnalyzerExecutor Resolve(bool enabled)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["AnalyzerIsolation:Enabled"] = enabled.ToString() }).Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddQodrionWorker(config);
            using var provider = services.BuildServiceProvider();
            return provider.GetRequiredService<IAnalyzerExecutor>();
        }

        Assert.IsType<ChildProcessAnalyzerExecutor>(Resolve(true));
        Assert.IsType<InProcessAnalyzerExecutor>(Resolve(false));
    }

    [Fact]
    public async Task InProcessExecutor_KeepsTheLegacyBehaviour()
    {
        var executor = new InProcessAnalyzerExecutor();

        var failed = await executor.RunAsync(new ThrowingAnalyzer(), Context(Path.GetTempPath()), CancellationToken.None);
        Assert.Equal(AnalyzerFailureKinds.Exception, failed.Failure!.Kind);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.RunAsync(new CancelAwareAnalyzer(), Context(Path.GetTempPath()), cts.Token));
    }

    public class CancelAwareAnalyzer : FakeAnalyzer
    {
        public override Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<Finding>>([]);
        }
    }

    [Fact]
    public void SummarizeFailures_IsNullWithoutFailures_AndFallsBackToNamesWithoutDetails()
    {
        Assert.Null(ScanWorker.SummarizeFailures(new ScanOrchestrationResult(true, null, Tech, [], [])));
        Assert.Equal("Başarısız analyzer: A, B.", ScanWorker.SummarizeFailures(new ScanOrchestrationResult(true, null, Tech, [], ["A", "B"])));
    }
}

[CollectionDefinition("AnalyzerIsolation", DisableParallelization = true)]
public class AnalyzerIsolationCollection;
