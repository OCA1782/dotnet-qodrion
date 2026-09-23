using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Qodrion.Worker.Messaging;
using Qodrion.Worker.Orchestration;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0115 — `ScanWorker.RunScanAsync`'in RabbitMQ/DI'dan bağımsız statik
/// halinin analyzer filtreleme ve zaman aşımı davranışlarını doğrular.
/// </summary>
public class ScanWorkerRunScanTests
{
    private static IReadOnlyList<IAnalyzer> AllAnalyzers =>
    [
        new GitleaksSecretScanner(),
        new DockerfileAnalyzer(),
    ];

    private static async Task<string> CreateSupportedProjectAsync()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-scan-");
        await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Sample.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Settings.cs"),
            "var key = \"AKIAABCDEFGHIJKLMNOP\";");
        await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Dockerfile"),
            "FROM mcr.microsoft.com/dotnet/aspnet:8.0\n");
        return dir.FullName;
    }

    [Fact]
    public async Task RunScanAsync_NoEnabledAnalyzers_RunsAllAnalyzers()
    {
        var path = await CreateSupportedProjectAsync();
        try
        {
            var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);

            var execution = await RunScanAsync(request);

            Assert.True(execution.Orchestration.Supported);
            Assert.Contains(execution.Orchestration.Findings, f => f.AnalyzerName == "GitleaksSecretScanner");
            Assert.Contains(execution.Orchestration.Findings, f => f.AnalyzerName == "DockerfileAnalyzer");
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task RunScanAsync_EnabledAnalyzersGiven_OnlyRunsMatchingOnesCaseInsensitive()
    {
        var path = await CreateSupportedProjectAsync();
        try
        {
            var request = new ScanRequested(
                Guid.NewGuid(), Guid.NewGuid(), path, [], EnabledAnalyzers: ["dockerfileanalyzer"]);

            var execution = await RunScanAsync(request);

            Assert.True(execution.Orchestration.Supported);
            Assert.DoesNotContain(execution.Orchestration.Findings, f => f.AnalyzerName == "GitleaksSecretScanner");
            Assert.Contains(execution.Orchestration.Findings, f => f.AnalyzerName == "DockerfileAnalyzer");
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task RunScanAsync_EnabledAnalyzersMatchesNothing_RunsNoAnalyzersButStillSupported()
    {
        var path = await CreateSupportedProjectAsync();
        try
        {
            var request = new ScanRequested(
                Guid.NewGuid(), Guid.NewGuid(), path, [], EnabledAnalyzers: ["NonExistentAnalyzer"]);

            var execution = await RunScanAsync(request);

            Assert.True(execution.Orchestration.Supported);
            Assert.Empty(execution.Orchestration.Findings);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task RunScanAsync_TimeoutExceeded_ReturnsFailedWithReason()
    {
        var path = await CreateSupportedProjectAsync();
        try
        {
            var request = new ScanRequested(
                Guid.NewGuid(), Guid.NewGuid(), path, [], TimeoutSeconds: 10);

            IReadOnlyList<IAnalyzer> analyzers = [new SlowAnalyzer()];
            var execution = await ScanWorker.RunScanAsync(analyzers, request with { TimeoutSeconds = 1 }, CancellationToken.None);

            Assert.False(execution.Orchestration.Supported);
            Assert.Contains("zaman aşımına", execution.Orchestration.Reason);
            Assert.Null(execution.FileHashes);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task RunScanAsync_NoTimeoutGiven_NeverCancels()
    {
        var path = await CreateSupportedProjectAsync();
        try
        {
            var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, [], TimeoutSeconds: null);

            var execution = await RunScanAsync(request);

            Assert.True(execution.Orchestration.Supported);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task RunScanAsync_Supported_AlwaysReturnsFileHashesForNextTime()
    {
        // QODR-0117 — incremental istenmese bile (PreviousFileHashes=null),
        // her başarılı taramada dosya hash haritası hesaplanıp dönülür ki
        // bir SONRAKİ tarama incremental isteyebilsin.
        var path = await CreateSupportedProjectAsync();
        try
        {
            var request = new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), path, []);

            var execution = await RunScanAsync(request);

            Assert.NotNull(execution.FileHashes);
            Assert.Contains(execution.FileHashes!.Keys, k => k.EndsWith("Dockerfile"));
            Assert.Empty(execution.SkippedFiles);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task RunScanAsync_WithPreviousHashesAndNoChanges_SkipsAllFiles_AndFindsNothingFresh()
    {
        var path = await CreateSupportedProjectAsync();
        try
        {
            var baseline = FileHashCalculator.Compute(path, []);
            var request = new ScanRequested(
                Guid.NewGuid(), Guid.NewGuid(), path, [], PreviousFileHashes: baseline);

            var execution = await RunScanAsync(request);

            Assert.True(execution.Orchestration.Supported);
            Assert.Empty(execution.Orchestration.Findings);
            Assert.Equal(baseline.Keys.Count, execution.SkippedFiles.Count);
            Assert.Contains(execution.SkippedFiles, f => f.EndsWith("Dockerfile"));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task RunScanAsync_WithPreviousHashesAndOneChangedFile_OnlyReAnalyzesThatFile()
    {
        var path = await CreateSupportedProjectAsync();
        try
        {
            var baseline = FileHashCalculator.Compute(path, []);

            // Dockerfile'ı değiştir (artık USER de var — QD-DOCKER-SEC-001 kaybolmalı,
            // ama bu, dosya "değişti" olarak işaretlendiği için yeniden analiz sonucu olmalı).
            await File.WriteAllTextAsync(Path.Combine(path, "Dockerfile"),
                "FROM mcr.microsoft.com/dotnet/aspnet:8.0\nUSER app\nHEALTHCHECK CMD [\"true\"]\n");

            var request = new ScanRequested(
                Guid.NewGuid(), Guid.NewGuid(), path, [], PreviousFileHashes: baseline);

            var execution = await RunScanAsync(request);

            Assert.True(execution.Orchestration.Supported);
            // Settings.cs (Gitleaks) değişmedi — bu turda TAZE üretilmedi (carry-forward API tarafında).
            Assert.DoesNotContain(execution.Orchestration.Findings, f => f.AnalyzerName == "GitleaksSecretScanner");
            // Dockerfile değişti — artık USER/HEALTHCHECK var, o bulgular kaybolmuş olmalı.
            Assert.DoesNotContain(execution.Orchestration.Findings, f => f.RuleId == "QD-DOCKER-SEC-001");
            Assert.DoesNotContain(execution.Orchestration.Findings, f => f.RuleId == "QD-DOCKER-SEC-002");
            Assert.DoesNotContain(execution.SkippedFiles, f => f.EndsWith("Dockerfile"));
            Assert.Contains(execution.SkippedFiles, f => f.EndsWith("Settings.cs"));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static Task<ScanExecutionResult> RunScanAsync(ScanRequested request) =>
        ScanWorker.RunScanAsync(AllAnalyzers, request, CancellationToken.None);

    private sealed class SlowAnalyzer : IAnalyzer
    {
        public string Name => "SlowAnalyzer";
        public string Version => "1.0.0";

        public bool CanAnalyze(ProjectTechStack techStack) => true;

        public async Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return [];
        }
    }
}
