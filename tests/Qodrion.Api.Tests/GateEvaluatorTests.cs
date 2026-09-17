using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

public class GateEvaluatorTests
{
    private static Finding MakeFinding(FindingCategory category, FindingSeverity severity) => new()
    {
        Id = Guid.NewGuid(),
        ScanRunId = Guid.NewGuid(),
        RuleId = "QD-TEST-001",
        Title = "Test finding",
        Category = category,
        Severity = severity,
        Confidence = FindingConfidence.High,
        FilePath = "src/File.cs",
        EvidenceType = "test",
        AnalyzerName = "TestAnalyzer",
        AnalyzerVersion = "1.0.0",
    };

    [Theory]
    [InlineData(39, GateResult.Pass)]
    [InlineData(40, GateResult.Warn)]
    [InlineData(69, GateResult.Warn)]
    [InlineData(70, GateResult.Block)]
    public void Evaluate_WithDefaultThresholds_MatchesPreviousHardcodedBehavior(int score, GateResult expected)
    {
        Assert.Equal(expected, GateEvaluator.Evaluate(score, []));
    }

    [Theory]
    [InlineData(9, GateResult.Pass)]
    [InlineData(10, GateResult.Warn)]
    [InlineData(19, GateResult.Warn)]
    [InlineData(20, GateResult.Block)]
    public void Evaluate_WithCustomThresholds_UsesTenantConfiguredValues(int score, GateResult expected)
    {
        Assert.Equal(expected, GateEvaluator.Evaluate(score, [], warnThreshold: 10, blockThreshold: 20));
    }

    [Fact]
    public void Evaluate_CriticalSecurityFinding_ForcesBlockEvenWithLenientCustomThresholds()
    {
        Finding[] findings = [MakeFinding(FindingCategory.Security, FindingSeverity.Critical)];

        var gate = GateEvaluator.Evaluate(0, findings, warnThreshold: 90, blockThreshold: 99);

        Assert.Equal(GateResult.Block, gate);
    }
}
