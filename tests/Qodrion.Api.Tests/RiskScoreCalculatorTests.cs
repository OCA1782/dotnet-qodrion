using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

public class RiskScoreCalculatorTests
{
    private static Finding MakeFinding(
        string ruleId,
        FindingCategory category,
        FindingSeverity severity,
        FindingConfidence confidence,
        string filePath = "src/File.cs") => new()
        {
            Id = Guid.NewGuid(),
            ScanRunId = Guid.NewGuid(),
            RuleId = ruleId,
            Title = "Test finding",
            Category = category,
            Severity = severity,
            Confidence = confidence,
            FilePath = filePath,
            EvidenceType = "test",
            AnalyzerName = "TestAnalyzer",
            AnalyzerVersion = "1.0.0",
        };

    [Fact]
    public void Calculate_NoFindings_ReturnsZeroScoreAndPass()
    {
        var result = RiskScoreCalculator.Calculate([], ProjectCriticality.High);

        Assert.Equal(0, result.OverallScore);
        var gate = GateEvaluator.Evaluate(result.OverallScore, []);
        Assert.Equal(GateResult.Pass, gate);
    }

    [Fact]
    public void Calculate_OnlyLowSeverityFindings_ResultsInPass()
    {
        Finding[] findings =
        [
            MakeFinding("QD-LEGACY-DEP-001", FindingCategory.Legacy, FindingSeverity.Low, FindingConfidence.Low),
        ];

        var result = RiskScoreCalculator.Calculate(findings, ProjectCriticality.Normal);
        var gate = GateEvaluator.Evaluate(result.OverallScore, findings);

        Assert.True(result.OverallScore < 40, $"Expected score < 40, got {result.OverallScore}");
        Assert.Equal(GateResult.Pass, gate);
    }

    [Fact]
    public void Calculate_ConcentratedCriticalFindings_ResultsInHighScoreAndBlock()
    {
        Finding[] findings = Enumerable.Range(0, 5)
            .Select(i => MakeFinding($"QD-DOTNET-ARCH-{i:000}", FindingCategory.Architecture, FindingSeverity.Critical, FindingConfidence.High, "src/God.cs"))
            .ToArray();

        var result = RiskScoreCalculator.Calculate(findings, ProjectCriticality.High);
        var gate = GateEvaluator.Evaluate(result.OverallScore, findings);

        Assert.True(result.OverallScore >= 70, $"Expected score >= 70, got {result.OverallScore}");
        Assert.Equal(GateResult.Block, gate);
    }

    [Fact]
    public void Evaluate_SingleCriticalSecurityFinding_ForcesBlockRegardlessOfScore()
    {
        Finding[] findings =
        [
            MakeFinding("QD-DOTNET-SEC-001", FindingCategory.Security, FindingSeverity.Critical, FindingConfidence.Low),
        ];

        var result = RiskScoreCalculator.Calculate(findings, ProjectCriticality.Low);

        Assert.True(result.OverallScore < 70, $"Expected an otherwise-moderate score, got {result.OverallScore}");

        var gate = GateEvaluator.Evaluate(result.OverallScore, findings);
        Assert.Equal(GateResult.Block, gate);
    }

    [Fact]
    public void Calculate_TestCoverageFinding_SetsTestCoverageFactorToMax()
    {
        Finding[] findings =
        [
            MakeFinding("QD-DOTNET-TEST-001", FindingCategory.Test, FindingSeverity.Medium, FindingConfidence.Medium),
        ];

        var result = RiskScoreCalculator.Calculate(findings, ProjectCriticality.Normal);

        Assert.Equal(100, result.Factors.TestCoverageRiskFactor);
    }
}
