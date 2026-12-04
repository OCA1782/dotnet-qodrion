using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Orchestration;
using Qodrion.Worker.Tests.GoldenRepo;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0054 — v6.1 bölüm 17 "Golden Risky Repo": gerçek analyzer
/// pipeline'ını (<see cref="ScanOrchestrator"/>) fixture repo üzerinde
/// çalıştırıp üretilen bulguları manifestle (<see
/// cref="GoldenRepoFixture.ExpectedFindingCounts"/>) karşılaştırır.
/// Kabul kriteri: Critical/High precision ≥ %85.
/// </summary>
public class GoldenRepoPrecisionTests
{
    [Fact]
    public async Task GoldenRepo_ProducesExactlyExpectedFindings_NoUnexpectedRuleIds()
    {
        var root = await GoldenRepoFixture.BuildAsync();
        try
        {
            var result = await ScanOrchestrator.RunAsync(root, ignoreRules: null, analyzers: GoldenRepoFixture.AnalyzersAtReferenceDate());

            Assert.True(result.Supported, result.Reason);
            Assert.False(result.HasPartialFailure, string.Join(", ", result.FailedAnalyzers));

            var actualCounts = result.Findings
                .GroupBy(f => f.RuleId)
                .ToDictionary(g => g.Key, g => g.Count());

            var unexpectedRuleIds = actualCounts.Keys
                .Except(GoldenRepoFixture.ExpectedFindingCounts.Keys)
                .ToList();
            Assert.True(unexpectedRuleIds.Count == 0,
                $"Unexpected (unmanifested) rule id(s) produced: {string.Join(", ", unexpectedRuleIds)}");

            foreach (var (ruleId, expectedCount) in GoldenRepoFixture.ExpectedFindingCounts)
            {
                actualCounts.TryGetValue(ruleId, out var actualCount);
                Assert.True(actualCount == expectedCount,
                    $"{ruleId}: expected {expectedCount} finding(s), got {actualCount}.");
            }

            Assert.Equal(GoldenRepoFixture.TotalExpectedFindings, result.Findings.Count);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task GoldenRepo_CriticalHighPrecision_IsAtLeast85Percent()
    {
        var root = await GoldenRepoFixture.BuildAsync();
        try
        {
            var result = await ScanOrchestrator.RunAsync(root, ignoreRules: null, analyzers: GoldenRepoFixture.AnalyzersAtReferenceDate());

            var criticalHighFindings = result.Findings
                .Where(f => f.Severity is Severity.Critical or Severity.High)
                .ToList();

            var truePositives = criticalHighFindings
                .Count(f => GoldenRepoFixture.ExpectedFindingCounts.ContainsKey(f.RuleId));
            var falsePositives = criticalHighFindings.Count - truePositives;

            Assert.True(criticalHighFindings.Count > 0, "Golden repo produced no Critical/High findings to measure precision against.");

            var precision = (double)truePositives / criticalHighFindings.Count;

            Assert.True(precision >= 0.85,
                $"Critical/High precision {precision:P0} below 85% target (TP={truePositives}, FP={falsePositives}, total={criticalHighFindings.Count}).");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
