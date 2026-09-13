using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

public class LegacyObsolescenceIndexCalculatorTests
{
    private static Finding MakeFinding(string ruleId, FindingCategory category = FindingCategory.Legacy) => new()
    {
        Id = Guid.NewGuid(),
        ScanRunId = Guid.NewGuid(),
        RuleId = ruleId,
        Title = "Test finding",
        Category = category,
        Severity = FindingSeverity.Medium,
        Confidence = FindingConfidence.Medium,
        FilePath = "src/File.cs",
        EvidenceType = "test",
        AnalyzerName = "TestAnalyzer",
        AnalyzerVersion = "1.0.0",
    };

    [Fact]
    public void Calculate_ModernProjectWithNoLegacyFindings_IsLow()
    {
        var index = LegacyObsolescenceIndexCalculator.Calculate([]);

        Assert.InRange(index, 0, 24);
        Assert.Equal("Düşük", LegacyObsolescenceIndexCalculator.Categorize(index));
    }

    [Fact]
    public void Calculate_CriticalEolPlusWebForms_IsHighOrAbove()
    {
        Finding[] findings =
        [
            MakeFinding("QD-LEGACY-EOL-001"),
            MakeFinding("QD-LEGACY-PATTERN-002"),
        ];

        var index = LegacyObsolescenceIndexCalculator.Calculate(findings);

        Assert.True(index >= 50, $"Expected index >= 50, got {index}");
        Assert.Equal("Yüksek", LegacyObsolescenceIndexCalculator.Categorize(index));
    }

    [Theory]
    [InlineData(0, "Düşük")]
    [InlineData(24, "Düşük")]
    [InlineData(25, "Orta")]
    [InlineData(49, "Orta")]
    [InlineData(50, "Yüksek")]
    [InlineData(74, "Yüksek")]
    [InlineData(75, "Kritik")]
    [InlineData(100, "Kritik")]
    public void Categorize_MapsScoreRangesCorrectly(int index, string expectedCategory)
    {
        Assert.Equal(expectedCategory, LegacyObsolescenceIndexCalculator.Categorize(index));
    }

    [Fact]
    public void Calculate_AllFiveFactorsMaxed_ReturnsHighScore()
    {
        Finding[] findings =
        [
            MakeFinding("QD-LEGACY-EOL-001"),
            MakeFinding("QD-LEGACY-DEP-001"),
            MakeFinding("QD-LEGACY-PATTERN-001"),
            MakeFinding("QD-LEGACY-PATTERN-002"),
            MakeFinding("QD-LEGACY-PATTERN-002"),
        ];

        var index = LegacyObsolescenceIndexCalculator.Calculate(findings);

        Assert.Equal("Kritik", LegacyObsolescenceIndexCalculator.Categorize(index));
    }
}
