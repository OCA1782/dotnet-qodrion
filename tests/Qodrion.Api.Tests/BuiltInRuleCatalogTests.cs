using Qodrion.Api.PolicyLite;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// Bu test, `Qodrion.Api.PolicyLite.BuiltInRuleCatalog`'un
/// `Qodrion.Worker`'daki analyzer'ların (ve `RuleCatalog.All`'daki
/// tanımlı ama henüz üretilmeyen kuralların) ürettiği tüm `RuleId`
/// değerlerinin bilinen tam listesiyle eşleştiğini doğrular. Api,
/// Worker'a referans veremediği için (proje ayrımı ilkesi) bu liste
/// elle senkronize tutulur — Worker'a yeni bir analyzer/kural
/// eklendiğinde bu test ve `BuiltInRuleCatalog` birlikte güncellenmelidir.
/// </summary>
public class BuiltInRuleCatalogTests
{
    private static readonly string[] ExpectedRuleIds =
    [
        // RuleCatalog.All (Qodrion.Worker) — 20 P0 kural
        "QD-DOTNET-ARCH-001", "QD-DOTNET-ARCH-002", "QD-DOTNET-ARCH-003", "QD-DOTNET-ARCH-004", "QD-DOTNET-ARCH-005",
        "QD-DOTNET-SEC-001", "QD-DOTNET-SEC-002", "QD-DOTNET-SEC-003", "QD-DOTNET-SEC-004", "QD-DOTNET-SEC-005",
        "QD-DOTNET-CONFIG-001", "QD-DOTNET-CONFIG-002", "QD-DOTNET-CONFIG-003", "QD-DOTNET-DEP-001", "QD-DOTNET-DEP-002",
        "QD-LEGACY-EOL-001", "QD-LEGACY-EOL-002", "QD-LEGACY-DEP-001", "QD-LEGACY-PATTERN-001", "QD-LEGACY-PATTERN-002",

        // DockerfileAnalyzer (P1, RuleCatalog dışı) — 3
        "QD-DOCKER-SEC-001", "QD-DOCKER-SEC-002", "QD-DOCKER-SEC-003",

        // TestDiscoveryAnalyzer (P1, RuleCatalog dışı) — 5 (QODR-0121: +TEST-003/004)
        "QD-DOTNET-TEST-001", "QD-DOTNET-TEST-002", "QD-DOTNET-TEST-003", "QD-DOTNET-TEST-004", "QD-DOTNET-TEST-005",

        // MaintainabilityAnalyzer (QODR-0121) — 5
        "QD-DOTNET-QUAL-001", "QD-DOTNET-QUAL-002", "QD-DOTNET-QUAL-003", "QD-DOTNET-QUAL-004", "QD-DOTNET-QUAL-005",

        // CiCdAnalyzer (QODR-0121) — 2
        "QD-CICD-001", "QD-CICD-002",

        // NuGetDependencyAnalyzer'ın canlı OSV.dev sorgusu (QODR-0112) — 1
        // (QODR-0139'da eklendi: analyzer bunu QODR-0112'den beri üretiyordu
        // ama katalogda hiç yoktu, bu yüzden Policy Lite üzerinden devre
        // dışı bırakılamıyordu.)
        "QD-DOTNET-DEP-003",

        // QODR-0179 — golden-scan kural boşlukları: CONFIG-004 (ayrıştırılamayan config), yeni SEC/CONFIG/DEP/CICD kuralları.
        "QD-DOTNET-CONFIG-004", "QD-DOTNET-CONFIG-005", "QD-DOTNET-SEC-006", "QD-DOTNET-SEC-007", "QD-DOTNET-SEC-008",
        "QD-DOTNET-DEP-004", "QD-CICD-003",
    ];

    [Fact]
    public void All_ContainsExactlyTheExpectedRuleIds()
    {
        var actualRuleIds = BuiltInRuleCatalog.All.Select(r => r.RuleId).ToHashSet();

        Assert.Equal(ExpectedRuleIds.Length, BuiltInRuleCatalog.All.Count);
        Assert.Equal(ExpectedRuleIds.ToHashSet(), actualRuleIds);
    }

    [Fact]
    public void All_HasNoDuplicateRuleIds()
    {
        var ruleIds = BuiltInRuleCatalog.All.Select(r => r.RuleId).ToList();
        Assert.Equal(ruleIds.Count, ruleIds.Distinct().Count());
    }

    [Fact]
    public void All_EveryRuleHasNonEmptyTitle()
    {
        Assert.All(BuiltInRuleCatalog.All, rule => Assert.False(string.IsNullOrWhiteSpace(rule.Title)));
    }
}
