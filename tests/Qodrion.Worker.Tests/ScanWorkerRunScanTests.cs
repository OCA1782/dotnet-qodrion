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

            var result = await RunScanAsync(request);

            Assert.True(result.Supported);
            Assert.Contains(result.Findings, f => f.AnalyzerName == "GitleaksSecretScanner");
            Assert.Contains(result.Findings, f => f.AnalyzerName == "DockerfileAnalyzer");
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

            var result = await RunScanAsync(request);

            Assert.True(result.Supported);
            Assert.DoesNotContain(result.Findings, f => f.AnalyzerName == "GitleaksSecretScanner");
            Assert.Contains(result.Findings, f => f.AnalyzerName == "DockerfileAnalyzer");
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

            var result = await RunScanAsync(request);

            Assert.True(result.Supported);
            Assert.Empty(result.Findings);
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
            var result = await ScanWorker.RunScanAsync(analyzers, request with { TimeoutSeconds = 1 }, CancellationToken.None);

            Assert.False(result.Supported);
            Assert.Contains("zaman aşımına", result.Reason);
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

            var result = await RunScanAsync(request);

            Assert.True(result.Supported);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static Task<ScanOrchestrationResult> RunScanAsync(ScanRequested request) =>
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
