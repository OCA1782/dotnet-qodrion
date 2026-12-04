using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0173 — gerçek Blast Radius (bağımlılık grafı), ölçülen Test Coverage Risk, kategori skorları, beş gate ve Build/Test→Block.
/// Beklenen değerler formülden elle hesaplanmış KESİN değerlerdir (yaklaşık/aralık assert'i yok).
/// </summary>
public class BuildTestGatesAndSignalsTests
{
    private static Finding F(string file, FindingSeverity sev = FindingSeverity.High, FindingCategory cat = FindingCategory.Security,
        FindingConfidence conf = FindingConfidence.High, string rule = "R") => new()
        {
            Id = Guid.NewGuid(), ScanRunId = Guid.NewGuid(), RuleId = rule, Title = "t", Category = cat, Severity = sev, Confidence = conf,
            FilePath = file, EvidenceType = "x", AnalyzerName = "A", AnalyzerVersion = "1",
        };

    private static ProjectImpactMessage Impact(string dir, int dependents, int total = 4) =>
        new(dir, Path.GetFileName(dir.TrimEnd('/', '\\')), dependents, total);

    private static readonly IReadOnlyList<ProjectImpactMessage> Graph =
    [
        Impact("/repo/src/Core", dependents: 2),     // 2 / (4-1) = 66.67 → 67
        Impact("/repo/src/Api", dependents: 0),
        Impact("/repo/src/Core/Sub", dependents: 3), // iç içe proje: en derin klasör sahibi
    ];

    // ------------------------------------------------------------------ Blast Radius

    [Theory]
    [InlineData("/repo/src/Core/A.cs", 67)]       // Core: round(100*2/3)
    [InlineData("/repo/src/Api/B.cs", 0)]         // yaprak proje: kimse bağımlı değil
    [InlineData("/repo/src/Core/Sub/C.cs", 100)]  // en derin eşleşme (Sub): 3/3
    [InlineData("/repo/Dockerfile", 0)]           // hiçbir projede değil: modül etkisi yok
    [InlineData("\\repo\\src\\Core\\A.cs", 67)]   // ters eğik çizgili yol da eşleşir
    [InlineData("/repo/src/CoreExtras/D.cs", 0)]  // önek tuzağı: "Core" ≠ "CoreExtras"
    public void BlastRadius_UsesTheOwningProjectsDependentRatio(string file, int expected)
    {
        var (factor, source) = RiskScoreCalculator.BlastRadius([F(file)], new RiskSignals(Graph));

        Assert.Equal(expected, factor);
        Assert.Equal(RiskSignalSources.DependencyGraph, source);
    }

    [Fact]
    public void BlastRadius_TakesTheMostImpactfulFinding()
    {
        var (factor, _) = RiskScoreCalculator.BlastRadius([F("/repo/src/Api/B.cs"), F("/repo/src/Core/A.cs")], new RiskSignals(Graph));
        Assert.Equal(67, factor);
    }

    [Fact]
    public void BlastRadius_SingleProjectRepo_IsZero_NotAnInflatedHundred()
    {
        var (factor, _) = RiskScoreCalculator.BlastRadius([F("/r/App/A.cs")], new RiskSignals([Impact("/r/App", 0, total: 1)]));
        Assert.Equal(0, factor);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void BlastRadius_WithoutAGraph_FallsBackToTheOldFileProxy(int? graphSize)
    {
        IReadOnlyList<ProjectImpactMessage>? impacts = graphSize is null ? null : [];
        var findings = new[] { F("a.cs"), F("a.cs"), F("a.cs"), F("b.cs") };

        var (factor, source) = RiskScoreCalculator.BlastRadius(findings, new RiskSignals(impacts));

        Assert.Equal(60, factor); // en çok bulgulu dosya: 3 × 20
        Assert.Equal(RiskSignalSources.FileProxy, source);
    }

    // ------------------------------------------------------------------ Test Coverage Risk

    [Theory]
    [InlineData(100.0, 0)]
    [InlineData(80.0, 20)]
    [InlineData(33.3, 67)]
    [InlineData(0.0, 100)]
    public void TestCoverageRisk_IsTheComplementOfMeasuredCoverage(double coverage, int expected)
    {
        var (factor, source) = RiskScoreCalculator.TestCoverageRisk([F("a.cs")], new RiskSignals(null, coverage));

        Assert.Equal(expected, factor);
        Assert.Equal(RiskSignalSources.Coverage, source);
    }

    [Fact]
    public void TestCoverageRisk_MeasuredCoverageWinsOverTheTestFindingProxy()
    {
        var withTestFinding = new[] { F("a.cs", rule: "QD-DOTNET-TEST-001") };
        Assert.Equal(0, RiskScoreCalculator.TestCoverageRisk(withTestFinding, new RiskSignals(null, 100.0)).Factor);
    }

    [Theory]
    [InlineData("QD-DOTNET-TEST-001", 100)]
    [InlineData("QD-DOTNET-SEC-001", 0)]
    public void TestCoverageRisk_WithoutCoverage_FallsBackToTheBinaryProxy(string ruleId, int expected)
    {
        var (factor, source) = RiskScoreCalculator.TestCoverageRisk([F("a.cs", rule: ruleId)], signals: null);

        Assert.Equal(expected, factor);
        Assert.Equal(RiskSignalSources.RuleProxy, source);
    }

    // ------------------------------------------------------------------ Skor + kategori skoru

    [Fact]
    public void Calculate_WithRealSignals_ProducesTheExactWeightedScore()
    {
        // Severity High=70 (×.40=28) + Criticality Normal=50 (×.20=10) + Blast 67 (×.20=13.4) + Coverage 80%→20 (×.10=2) + Confidence High=100 (×.10=10) = 63.4
        var result = RiskScoreCalculator.Calculate([F("/repo/src/Core/A.cs")], ProjectCriticality.Normal, new RiskSignals(Graph, 80.0));

        Assert.Equal(63, result.OverallScore);
        Assert.Equal(67, result.Factors.BlastRadiusFactor);
        Assert.Equal(20, result.Factors.TestCoverageRiskFactor);
        Assert.Equal(RiskSignalSources.DependencyGraph, result.Factors.BlastRadiusSource);
        Assert.Equal(RiskSignalSources.Coverage, result.Factors.TestCoverageSource);
    }

    [Fact]
    public void Calculate_WithoutSignals_IsExactlyTheLegacyScore()
    {
        // Geriye dönük uyum: Severity 28 + Crit 10 + Blast (1 bulgu/dosya→20)×.2=4 + Coverage 0 + Conf 10 = 52
        var result = RiskScoreCalculator.Calculate([F("a.cs")], ProjectCriticality.Normal);

        Assert.Equal(52, result.OverallScore);
        Assert.Equal(RiskSignalSources.FileProxy, result.Factors.BlastRadiusSource);
        Assert.Equal(RiskSignalSources.RuleProxy, result.Factors.TestCoverageSource);
    }

    [Fact]
    public void Calculate_CategoryScores_ApplyTheSameModelToEachCategorysFindings()
    {
        var findings = new[]
        {
            F("a.cs", FindingSeverity.High, FindingCategory.Security, FindingConfidence.High),
            F("b.cs", FindingSeverity.Low, FindingCategory.Maintainability, FindingConfidence.Medium),
        };

        var scores = RiskScoreCalculator.Calculate(findings, ProjectCriticality.Normal).CategoryScores!;

        // Security: 28 + 10 + 4 + 0 + 10 = 52 · Maintainability: Low=10→4 + 10 + 4 + 0 + Medium=60→6 = 24
        Assert.Equal(52, scores["Security"]);
        Assert.Equal(24, scores["Maintainability"]);
        Assert.Equal(Enum.GetNames<FindingCategory>().Order(), scores.Keys.Order()); // bulgusuz kategoriler de listelenir
        Assert.All(scores.Where(kv => kv.Key is not ("Security" or "Maintainability")), kv => Assert.Equal(0, kv.Value));
    }

    // ------------------------------------------------------------------ Gate matrisi

    private static GateInputs Inputs(
        int score = 10, IReadOnlyList<Finding>? findings = null, bool requested = false, BuildTestMessage? bt = null,
        int hidden = 0, int reopened = 0, int reopenedSerious = 0, int warn = 40, int block = 70) =>
        new(score, findings ?? [], requested, bt, hidden, reopened, reopenedSerious, warn, block);

    private static BuildTestMessage Bt(string outcome, int errors = 0, int? failed = null, string? reason = null) =>
        new(outcome, errors, 0, null, null, failed, null, null, reason, null);

    private static string ResultOf(GateMatrixResult m, string gate) => m.Gates.Single(g => g.Gate == gate).Result;

    [Fact]
    public void Matrix_AlwaysReportsExactlyTheFiveGates()
    {
        var m = GateMatrix.Evaluate(Inputs());

        Assert.Equal(
            [GateNames.BuildTest, GateNames.Security, GateNames.Policy, GateNames.ReleaseRisk, GateNames.PostRemediation],
            m.Gates.Select(g => g.Gate));
        Assert.Equal(GateResult.Pass, m.Overall);
    }

    [Fact]
    public void Matrix_BuildTestNotRequested_IsNotEvaluated_AndNeverAffectsTheOverallResult()
    {
        var m = GateMatrix.Evaluate(Inputs(requested: false, bt: Bt("BuildFailed", errors: 3))); // istenmediyse sonuç görmezden gelinir

        Assert.Equal("NotEvaluated", ResultOf(m, GateNames.BuildTest));
        Assert.Equal(GateResult.Pass, m.Overall);
    }

    [Theory]
    [InlineData("Passed", "Pass", GateResult.Pass)]
    [InlineData("BuildFailed", "Block", GateResult.Block)]
    [InlineData("TestsFailed", "Block", GateResult.Block)]
    [InlineData("TimedOut", "Warn", GateResult.Warn)]
    [InlineData("NotRun", "Warn", GateResult.Warn)] // istendi ama çalışamadı → "geçti" denemez, bloklamak da haksızlık
    public void Matrix_BuildTestOutcomes_MapToTheExpectedGate(string outcome, string gate, GateResult overall)
    {
        var m = GateMatrix.Evaluate(Inputs(score: 0, requested: true, bt: Bt(outcome)));

        Assert.Equal(gate, ResultOf(m, GateNames.BuildTest));
        Assert.Equal(overall, m.Overall); // skor 0 olsa bile build/test Block üretir
    }

    [Fact]
    public void Matrix_BuildTestRequestedButNoResultAtAll_Warns()
    {
        Assert.Equal("Warn", ResultOf(GateMatrix.Evaluate(Inputs(requested: true, bt: null)), GateNames.BuildTest));
    }

    [Fact]
    public void Matrix_BuildFailureReasonsAreExplained()
    {
        var m = GateMatrix.Evaluate(Inputs(requested: true, bt: Bt("TestsFailed", failed: 4)));
        Assert.Equal("4 test başarısız.", m.Gates.Single(g => g.Gate == GateNames.BuildTest).Reason);

        m = GateMatrix.Evaluate(Inputs(requested: true, bt: Bt("BuildFailed", errors: 2)));
        Assert.Equal("Build başarısız (2 hata).", m.Gates.Single(g => g.Gate == GateNames.BuildTest).Reason);
    }

    [Theory]
    [InlineData(FindingSeverity.Critical, FindingCategory.Security, "Block")]
    [InlineData(FindingSeverity.High, FindingCategory.Security, "Pass")]
    [InlineData(FindingSeverity.Critical, FindingCategory.Maintainability, "Pass")]
    public void Matrix_SecurityGate_BlocksOnlyCriticalSecurityFindings_RegardlessOfScore(FindingSeverity sev, FindingCategory cat, string expected)
    {
        Assert.Equal(expected, ResultOf(GateMatrix.Evaluate(Inputs(score: 0, findings: [F("a.cs", sev, cat)])), GateNames.Security));
    }

    [Theory]
    [InlineData(39, "Pass")]
    [InlineData(40, "Warn")]
    [InlineData(69, "Warn")]
    [InlineData(70, "Block")]
    public void Matrix_ReleaseRiskGate_UsesDefaultThresholds(int score, string expected)
    {
        Assert.Equal(expected, ResultOf(GateMatrix.Evaluate(Inputs(score: score)), GateNames.ReleaseRisk));
    }

    [Fact]
    public void Matrix_ReleaseRiskGate_UsesTenantThresholds()
    {
        Assert.Equal("Block", ResultOf(GateMatrix.Evaluate(Inputs(score: 50, warn: 20, block: 50)), GateNames.ReleaseRisk));
        Assert.Equal("Pass", ResultOf(GateMatrix.Evaluate(Inputs(score: 50, warn: 60, block: 90)), GateNames.ReleaseRisk));
    }

    [Theory]
    [InlineData(0, "Pass")]
    [InlineData(1, "Warn")]
    public void Matrix_PolicyGate_WarnsWhenDisabledRulesHidSeriousFindings(int hidden, string expected)
    {
        Assert.Equal(expected, ResultOf(GateMatrix.Evaluate(Inputs(hidden: hidden)), GateNames.Policy));
    }

    [Theory]
    [InlineData(0, 0, "Pass")]
    [InlineData(2, 0, "Warn")]
    [InlineData(2, 1, "Block")]
    public void Matrix_PostRemediationGate_FlagsReappearedFindings(int reopened, int serious, string expected)
    {
        Assert.Equal(expected, ResultOf(GateMatrix.Evaluate(Inputs(reopened: reopened, reopenedSerious: serious)), GateNames.PostRemediation));
    }

    [Fact]
    public void Matrix_PolicyGate_IsAdvisory_AndNeverChangesTheOverallResult()
    {
        var m = GateMatrix.Evaluate(Inputs(score: 0, hidden: 5));

        Assert.Equal("Warn", ResultOf(m, GateNames.Policy)); // görünür
        Assert.Equal(GateResult.Pass, m.Overall);            // ama genel kararı değiştirmez
        Assert.Equal([GateNames.Policy], GateMatrix.AdvisoryGates);
    }

    [Fact]
    public void Matrix_Overall_IsTheWorstEvaluatedGate()
    {
        var m = GateMatrix.Evaluate(Inputs(score: 45, reopened: 1)); // ReleaseRisk Warn, PostRemediation Warn
        Assert.Equal(GateResult.Warn, m.Overall);

        m = GateMatrix.Evaluate(Inputs(score: 45, requested: true, bt: Bt("TestsFailed", failed: 1)));
        Assert.Equal(GateResult.Block, m.Overall);
    }

    // ------------------------------------------------------------------ Tüketici (ScanCompleted → RiskScore/ScanRun)

    private static QodrionDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task<(Guid ProjectId, Guid ScanId)> SeedAsync(QodrionDbContext db, bool buildTest)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "S", LocalPathHash = "h", Criticality = ProjectCriticality.Normal };
        var scan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning, BuildTestEnabled = buildTest };
        db.AddRange(tenant, project, scan);
        await db.SaveChangesAsync();
        return (project.Id, scan.Id);
    }

    private static ScanFindingMessage Msg(string file, string category = "Maintainability", string severity = "Low") =>
        new("QD-X", "t", category, severity, "High", file, 1, 1, "syntax", null, "A", "1", null);

    private static Task HandleAsync(QodrionDbContext db, ScanCompleted m) =>
        ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, m, CancellationToken.None);

    [Fact]
    public async Task Consumer_BuildFailure_BlocksTheGate_EvenWithAHarmlessLowSeverityScan()
    {
        await using var db = CreateContext();
        var (projectId, scanId) = await SeedAsync(db, buildTest: true);
        var bt = new BuildTestMessage("BuildFailed", 3, 1, null, null, null, null, null, "dotnet build başarısız oldu.", "error CS1002");

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [Msg("/r/a.cs")], Signals: new ScanSignals(null, bt)));

        var risk = await db.RiskScores.SingleAsync();
        Assert.Equal(GateResult.Block, risk.GateResult);
        var gates = JsonSerializer.Deserialize<List<GateDecision>>(risk.GatesJson!)!;
        Assert.Equal("Block", gates.Single(g => g.Gate == GateNames.BuildTest).Result);
        Assert.Equal("Pass", gates.Single(g => g.Gate == GateNames.ReleaseRisk).Result); // skorun kendisi düşük
        Assert.Contains("BuildFailed", (await db.ScanRuns.SingleAsync()).BuildTestResultJson);
    }

    [Fact]
    public async Task Consumer_UsesTheDependencyGraphAndMeasuredCoverage_AndRecordsTheirSources()
    {
        await using var db = CreateContext();
        var (projectId, scanId) = await SeedAsync(db, buildTest: true);
        var bt = new BuildTestMessage("Passed", 0, 0, 10, 10, 0, 0, 80.0, null, null);
        var signals = new ScanSignals([Impact("/repo/src/Core", 2)], bt);

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null,
            [Msg("/repo/src/Core/A.cs", "Security", "High")], Signals: signals));

        var risk = await db.RiskScores.SingleAsync();
        var factors = JsonSerializer.Deserialize<RiskFactorBreakdown>(risk.FactorsJson!)!;
        Assert.Equal(67, factors.BlastRadiusFactor);
        Assert.Equal(20, factors.TestCoverageRiskFactor);
        Assert.Equal(RiskSignalSources.DependencyGraph, factors.BlastRadiusSource);
        Assert.Equal(RiskSignalSources.Coverage, factors.TestCoverageSource);
        Assert.Equal(63, risk.OverallScore); // 28 + 10 + 13.4 + 2 + 10 = 63.4
        Assert.Equal(63, JsonSerializer.Deserialize<Dictionary<string, int>>(risk.CategoryScoresJson!)!["Security"]);
        Assert.Equal("Pass", JsonSerializer.Deserialize<List<GateDecision>>(risk.GatesJson!)!.Single(g => g.Gate == GateNames.BuildTest).Result);
    }

    [Fact]
    public async Task Consumer_WithoutSignals_KeepsLegacyBehaviour_AndBuildTestGateIsNotEvaluated()
    {
        await using var db = CreateContext();
        var (projectId, scanId) = await SeedAsync(db, buildTest: false);

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [Msg("a.cs", "Security", "High")]));

        var risk = await db.RiskScores.SingleAsync();
        Assert.Equal(52, risk.OverallScore);
        Assert.Equal(GateResult.Warn, risk.GateResult);
        var gates = JsonSerializer.Deserialize<List<GateDecision>>(risk.GatesJson!)!;
        Assert.Equal("NotEvaluated", gates.Single(g => g.Gate == GateNames.BuildTest).Result);
        Assert.Null((await db.ScanRuns.SingleAsync()).BuildTestResultJson);
    }

    [Fact]
    public async Task Consumer_PolicyHidingAHighFinding_WarnsOnThePolicyGate()
    {
        await using var db = CreateContext();
        var (projectId, scanId) = await SeedAsync(db, buildTest: false);
        var tenantId = (await db.Projects.SingleAsync()).TenantId;
        var pack = new PolicyPack { Id = Guid.NewGuid(), TenantId = tenantId, Name = "p", Version = "1", IsActive = true };
        db.PolicyPacks.Add(pack);
        db.PolicyRules.Add(new PolicyRule { Id = Guid.NewGuid(), PolicyPackId = pack.Id, RuleId = "QD-OFF", RuleJson = "{}", IsEnabled = false });
        await db.SaveChangesAsync();

        var hidden = new ScanFindingMessage("QD-OFF", "t", "Security", "High", "High", "a.cs", 1, 1, "syntax", null, "A", "1", null);
        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [hidden, Msg("b.cs")]));

        var gates = JsonSerializer.Deserialize<List<GateDecision>>((await db.RiskScores.SingleAsync()).GatesJson!)!;
        Assert.Equal("Warn", gates.Single(g => g.Gate == GateNames.Policy).Result);
        Assert.Equal(GateResult.Pass, (await db.RiskScores.SingleAsync()).GateResult); // bilgi amaçlı: genel karar değişmez
    }

    [Fact]
    public async Task Consumer_ReappearingFixedFinding_TriggersThePostRemediationGate()
    {
        await using var db = CreateContext();
        var (projectId, firstScan) = await SeedAsync(db, buildTest: false);
        await HandleAsync(db, new ScanCompleted(firstScan, projectId, "Completed", null, null, [Msg("a.cs", "Security", "High")]));
        var old = await db.Findings.SingleAsync();
        old.LifecycleStatus = FindingLifecycleStatus.Fixed;
        var second = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(second);
        await db.SaveChangesAsync();

        await HandleAsync(db, new ScanCompleted(second.Id, projectId, "Completed", null, null, [Msg("a.cs", "Security", "High")]));

        var risk = await db.RiskScores.SingleAsync(r => r.ScanRunId == second.Id);
        var gates = JsonSerializer.Deserialize<List<GateDecision>>(risk.GatesJson!)!;
        Assert.Equal("Block", gates.Single(g => g.Gate == GateNames.PostRemediation).Result); // High → ciddi
        Assert.Equal(GateResult.Block, risk.GateResult);
    }
}
