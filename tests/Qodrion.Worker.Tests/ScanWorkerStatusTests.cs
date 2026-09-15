using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Qodrion.Worker.Orchestration;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0056 — v6.1 bölüm 17 "Performance" satırının "partial result
/// çalışır" kısmı: bir analyzer başarısız olduğunda diğerlerinin
/// bulgularının korunduğunu ve doğru durumun hesaplandığını doğrular.
/// </summary>
public class ScanWorkerStatusTests
{
    private static readonly ProjectTechStack SampleTechStack = new(true, true, false, false, false, "dotnet-modern");

    [Fact]
    public void DetermineStatus_Unsupported_ReturnsFailed()
    {
        var result = new ScanOrchestrationResult(false, "NoRecognizedDotNetProjectFiles", null, [], []);
        Assert.Equal("Failed", ScanWorker.DetermineStatus(result));
    }

    [Fact]
    public void DetermineStatus_SupportedWithFailedAnalyzer_ReturnsPartialCompleted()
    {
        var finding = new Finding(
            RuleId: "QD-DOTNET-SEC-001", Title: "t", Category: FindingCategory.Security, Severity: Severity.Critical,
            Confidence: Confidence.High, FilePath: "a.cs", LineStart: 1, LineEnd: 1, EvidenceType: "e",
            EvidenceHash: null, AnalyzerName: "GitleaksSecretScanner", AnalyzerVersion: "1.0.0", RemediationHint: null);
        var result = new ScanOrchestrationResult(true, null, SampleTechStack, [finding], ["RoslynArchitectureAnalyzer"]);

        Assert.Equal("PartialCompleted", ScanWorker.DetermineStatus(result));
        Assert.Single(result.Findings);
    }

    [Fact]
    public void DetermineStatus_SupportedNoFailures_ReturnsCompleted()
    {
        var result = new ScanOrchestrationResult(true, null, SampleTechStack, [], []);
        Assert.Equal("Completed", ScanWorker.DetermineStatus(result));
    }
}
