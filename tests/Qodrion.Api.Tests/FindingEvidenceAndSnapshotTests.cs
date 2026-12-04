using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Ai;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Findings;
using Qodrion.Api.Messaging;
using Qodrion.Api.Reports;
using Qodrion.Api.Risk;
using Qodrion.Api.Scans;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0171 — v6.1 §13 veri modeli: <c>FindingEvidence</c> (ayrı kanıt tablosu), <c>RepositorySnapshot</c> (scan'in kaynak
/// kimliği) ve <c>RiskScore.scope/thresholds_json</c>. Tüketici (ScanCompleted → DB), API yanıtları ve rapor kanıt eki.
/// </summary>
public class FindingEvidenceAndSnapshotTests
{
    private static QodrionDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task<(Guid TenantId, Guid ProjectId, Guid ScanId)> SeedScanAsync(QodrionDbContext db, DateTime? createdAt = null)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scan = new ScanRun
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = createdAt ?? DateTime.UtcNow,
        };
        db.AddRange(tenant, project, scan);
        await db.SaveChangesAsync();
        return (tenant.Id, project.Id, scan.Id);
    }

    private static ScanFindingMessage Msg(string ruleId, string file, int? start, int? end, string? hash = null, string? snippet = null) =>
        new(ruleId, "t", "Security", "High", "High", file, start, end, "syntax", hash, "SecurityAnalyzer", "1.0.0", null, snippet);

    private static Task HandleAsync(QodrionDbContext db, ScanCompleted message) =>
        ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

    // ------------------------------------------------------------------ FindingEvidence

    [Fact]
    public async Task Consumer_WritesOneEvidenceRowPerFinding_WithLocationHashAndTruncatedSnippet()
    {
        await using var db = CreateContext();
        var (_, projectId, scanId) = await SeedScanAsync(db);
        var longSnippet = new string('x', FindingEvidence.MaxRedactedSnippetLength + 250);

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null,
        [
            Msg("R1", "a.cs", null, null),
            Msg("R2", "b.cs", 10, 10, hash: "H2"),
            Msg("R3", "c.cs", 5, 12, snippet: "password = \"***\""),
            Msg("R4", "d.cs", 1, 1, snippet: longSnippet),
        ]));

        var evidence = await db.FindingEvidences.Include(e => e.Finding).ToListAsync();
        Assert.Equal(4, evidence.Count);
        string Loc(string rule) => evidence.Single(e => e.Finding!.RuleId == rule).Location;
        Assert.Equal("a.cs", Loc("R1"));
        Assert.Equal("b.cs:10", Loc("R2"));
        Assert.Equal("c.cs:5-12", Loc("R3"));
        Assert.Equal("H2", evidence.Single(e => e.Finding!.RuleId == "R2").SnippetHash);
        Assert.Equal("syntax", evidence.Single(e => e.Finding!.RuleId == "R1").EvidenceType);
        Assert.Equal("password = \"***\"", evidence.Single(e => e.Finding!.RuleId == "R3").RedactedSnippet);
        Assert.Equal(FindingEvidence.MaxRedactedSnippetLength, evidence.Single(e => e.Finding!.RuleId == "R4").RedactedSnippet!.Length);
        Assert.Null(evidence.Single(e => e.Finding!.RuleId == "R1").RedactedSnippet);
    }

    [Fact]
    public async Task Consumer_DoesNotWriteEvidenceForFindingsFilteredByPolicy()
    {
        await using var db = CreateContext();
        var (tenantId, projectId, scanId) = await SeedScanAsync(db);
        var pack = new PolicyPack { Id = Guid.NewGuid(), TenantId = tenantId, Name = "p", Version = "1", IsActive = true };
        db.PolicyPacks.Add(pack);
        db.PolicyRules.Add(new PolicyRule { Id = Guid.NewGuid(), PolicyPackId = pack.Id, RuleId = "OFF", RuleJson = "{}", IsEnabled = false });
        await db.SaveChangesAsync();

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [Msg("OFF", "a.cs", 1, 1), Msg("ON", "b.cs", 1, 1)]));

        var evidence = await db.FindingEvidences.Include(e => e.Finding).ToListAsync();
        Assert.Equal("ON", Assert.Single(evidence).Finding!.RuleId);
    }

    [Fact]
    public async Task Consumer_CarriesForwardEvidenceSnippetOfSkippedFileFindings()
    {
        await using var db = CreateContext();
        var (_, projectId, firstScanId) = await SeedScanAsync(db, DateTime.UtcNow.AddMinutes(-5));
        await HandleAsync(db, new ScanCompleted(firstScanId, projectId, "Completed", null, null,
            [new ScanFindingMessage("QD-DOTNET-SEC-004", "t", "Security", "High", "High", "src/Hash.cs", 3, 3, "syntax", "HX",
                "SecurityAnalyzer", "1.0.0", null, "MD5.Create()")]));

        var second = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = DateTime.UtcNow };
        db.ScanRuns.Add(second);
        await db.SaveChangesAsync();

        await HandleAsync(db, new ScanCompleted(second.Id, projectId, "Completed", null, null, [],
            FileHashesJson: "{}", SkippedFiles: ["src/Hash.cs"]));

        var carried = await db.Findings.SingleAsync(f => f.ScanRunId == second.Id);
        var evidence = await db.FindingEvidences.SingleAsync(e => e.FindingId == carried.Id);
        Assert.Equal("src/Hash.cs:3", evidence.Location);
        Assert.Equal("HX", evidence.SnippetHash);
        Assert.Equal("MD5.Create()", evidence.RedactedSnippet);
    }

    [Fact]
    public void Evidence_FormatLocationAndTruncate_AreStable()
    {
        Assert.Equal("a.cs", FindingEvidence.FormatLocation("a.cs", null, null));
        Assert.Equal("a.cs", FindingEvidence.FormatLocation("a.cs", null, 9));
        Assert.Equal("a.cs:4", FindingEvidence.FormatLocation("a.cs", 4, null));
        Assert.Equal("a.cs:4", FindingEvidence.FormatLocation("a.cs", 4, 4));
        Assert.Equal("a.cs:4-9", FindingEvidence.FormatLocation("a.cs", 4, 9));
        Assert.Null(FindingEvidence.Truncate(null));
        Assert.Equal("ab", FindingEvidence.Truncate("ab"));
    }

    // ------------------------------------------------------------------ RepositorySnapshot

    [Fact]
    public async Task Consumer_CreatesSnapshot_WithCommitBranchAndFileIndexSummary_AndLinksTheScan()
    {
        await using var db = CreateContext();
        var (_, projectId, scanId) = await SeedScanAsync(db);

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [],
            FileHashesJson: """{"b.cs":"2","a.cs":"1"}""", CommitSha: "0123abcd", Branch: "main"));

        var scan = await db.ScanRuns.Include(s => s.Snapshot).SingleAsync(s => s.Id == scanId);
        Assert.NotNull(scan.SnapshotId);
        Assert.Equal("0123abcd", scan.Snapshot!.CommitSha);
        Assert.Equal("main", scan.Snapshot.Branch);
        Assert.Equal(projectId, scan.Snapshot.ProjectId);
        Assert.Equal(2, scan.Snapshot.FileCount);
        Assert.Equal(64, scan.Snapshot.FileHashIndexSha256!.Length);
        Assert.Null(scan.Snapshot.ArtifactRef);
    }

    [Fact]
    public async Task Snapshot_FileIndexFingerprint_IsOrderIndependent_AndChangesWithContent()
    {
        await using var db = CreateContext();
        var (_, projectId, scan1) = await SeedScanAsync(db);
        await HandleAsync(db, new ScanCompleted(scan1, projectId, "Completed", null, null, [], FileHashesJson: """{"b.cs":"2","a.cs":"1"}"""));

        var scan2 = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        var scan3 = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.AddRange(scan2, scan3);
        await db.SaveChangesAsync();
        await HandleAsync(db, new ScanCompleted(scan2.Id, projectId, "Completed", null, null, [], FileHashesJson: """{"a.cs":"1","b.cs":"2"}"""));
        await HandleAsync(db, new ScanCompleted(scan3.Id, projectId, "Completed", null, null, [], FileHashesJson: """{"a.cs":"1","b.cs":"CHANGED"}"""));

        async Task<string?> Sha(Guid id) => (await db.ScanRuns.Include(s => s.Snapshot).SingleAsync(s => s.Id == id)).Snapshot!.FileHashIndexSha256;
        Assert.Equal(await Sha(scan1), await Sha(scan2.Id));
        Assert.NotEqual(await Sha(scan1), await Sha(scan3.Id));
    }

    [Fact]
    public async Task Consumer_WithoutAnyRepositoryIdentity_CreatesNoSnapshot()
    {
        await using var db = CreateContext();
        var (_, projectId, scanId) = await SeedScanAsync(db);

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Failed", "PathNotFound", null, []));

        Assert.Null((await db.ScanRuns.SingleAsync(s => s.Id == scanId)).SnapshotId);
        Assert.Empty(db.RepositorySnapshots);
    }

    [Fact]
    public async Task Consumer_WithUnreadableFileIndex_StillStoresSnapshotIdentity()
    {
        await using var db = CreateContext();
        var (_, projectId, scanId) = await SeedScanAsync(db);

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [], FileHashesJson: "not json", CommitSha: "abc"));

        var snapshot = await db.RepositorySnapshots.SingleAsync();
        Assert.Equal("abc", snapshot.CommitSha);
        Assert.Null(snapshot.FileCount);
        Assert.Null(snapshot.FileHashIndexSha256);
    }

    // ------------------------------------------------------------------ RiskScore scope + thresholds_json

    [Fact]
    public async Task RiskScore_RecordsScanScope_AndDefaultThresholds()
    {
        await using var db = CreateContext();
        var (_, projectId, scanId) = await SeedScanAsync(db);

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [Msg("R1", "a.cs", 1, 1)]));

        var score = await db.RiskScores.SingleAsync();
        Assert.Equal("Scan", score.ScopeType);
        Assert.Equal(scanId, score.ScopeId);
        using var json = JsonDocument.Parse(score.ThresholdsJson!);
        Assert.Equal(40, json.RootElement.GetProperty("warn").GetInt32());
        Assert.Equal(70, json.RootElement.GetProperty("block").GetInt32());
        Assert.True(json.RootElement.GetProperty("criticalSecurityAutoBlock").GetBoolean());
        Assert.Equal("default", json.RootElement.GetProperty("source").GetString());
    }

    [Fact]
    public async Task RiskScore_RecordsTheTenantConfiguredThresholdsUsedForTheGate()
    {
        await using var db = CreateContext();
        var (tenantId, projectId, scanId) = await SeedScanAsync(db);
        db.GateThresholdConfigs.Add(new GateThresholdConfig { Id = Guid.NewGuid(), TenantId = tenantId, WarnThreshold = 20, BlockThreshold = 50 });
        await db.SaveChangesAsync();

        await HandleAsync(db, new ScanCompleted(scanId, projectId, "Completed", null, null, [Msg("R1", "a.cs", 1, 1)]));

        using var json = JsonDocument.Parse((await db.RiskScores.SingleAsync()).ThresholdsJson!);
        Assert.Equal(20, json.RootElement.GetProperty("warn").GetInt32());
        Assert.Equal(50, json.RootElement.GetProperty("block").GetInt32());
        Assert.Equal("tenant", json.RootElement.GetProperty("source").GetString());
    }

    // ------------------------------------------------------------------ Raporlar kanıtı yeni modelden okur

    /// <summary>Rapor AI anlatımı bu testin konusu değil; sağlayıcı hata verir, derleyici bunu zarifçe yutar (QODR-0094).</summary>
    private sealed class FailingAi : IAiProviderResolver, IAiProvider
    {
        public Task<IAiProvider> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default) => Task.FromResult<IAiProvider>(this);

        public Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("AI bu testte kullanılamaz.");
    }

    [Fact]
    public async Task Report_EvidenceAppendix_ReadsFromFindingEvidence_AndFallsBackToTheFindingForLegacyRows()
    {
        await using var db = CreateContext();
        var (_, projectId, scanId) = await SeedScanAsync(db);
        Finding NewFinding(string rule) => new()
        {
            Id = Guid.NewGuid(), ScanRunId = scanId, RuleId = rule, Title = "t", Category = FindingCategory.Security,
            Severity = FindingSeverity.Medium, Confidence = FindingConfidence.Medium, FilePath = "x.cs",
            EvidenceType = "legacy-type", EvidenceHash = "LEGACY", AnalyzerName = "A", AnalyzerVersion = "1",
        };
        var migrated = NewFinding("MIGRATED");
        var legacy = NewFinding("LEGACY-ROW");
        db.AddRange(migrated, legacy);
        db.FindingEvidences.Add(new FindingEvidence
        {
            Id = Guid.NewGuid(), FindingId = migrated.Id, EvidenceType = "new-type", Location = "x.cs:1", SnippetHash = "NEWHASH",
        });
        await db.SaveChangesAsync();

        var model = await ReportContentBuilder.BuildAsync(db, scanId, new FailingAi(), NullLogger.Instance);

        var fromNew = model.EvidenceAppendix.Rows.Single(r => r.RuleId == "MIGRATED");
        Assert.Equal("new-type", fromNew.EvidenceType);
        Assert.Equal("NEWHASH", fromNew.EvidenceHash);
        var fromFinding = model.EvidenceAppendix.Rows.Single(r => r.RuleId == "LEGACY-ROW");
        Assert.Equal("legacy-type", fromFinding.EvidenceType);
        Assert.Equal("LEGACY", fromFinding.EvidenceHash);
    }

    // ------------------------------------------------------------------ API yanıtları

    private static async Task<(HttpClient Client, Guid TenantId)> LoginAdminAsync(CustomWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin", new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!")))
            .Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");
        return (client, me!.TenantId);
    }

    [Fact]
    public async Task Api_FindingDetail_ReturnsEvidence_ScanReturnsCommitAndBranch_RiskScoreReturnsScopeAndThresholds()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, tenantId) = await LoginAdminAsync(factory);

        Guid scanId, findingId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "P", LocalPathHash = "h" };
            var scan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning };
            db.AddRange(project, scan);
            await db.SaveChangesAsync();
            await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance,
                new ScanCompleted(scan.Id, project.Id, "Completed", null, null,
                    [Msg("QD-X-1", "src/A.cs", 7, 9, hash: "HH", snippet: "var k = \"***\";")],
                    FileHashesJson: """{"src/A.cs":"1"}""", CommitSha: "deadbeef", Branch: "release/1.0"), CancellationToken.None);
            scanId = scan.Id;
            findingId = (await db.Findings.SingleAsync(f => f.ScanRunId == scan.Id)).Id;
        }

        var finding = await client.GetFromJsonAsync<FindingResponse>($"/api/findings/{findingId}");
        var evidence = Assert.Single(finding!.Evidence!);
        Assert.Equal("src/A.cs:7-9", evidence.Location);
        Assert.Equal("HH", evidence.SnippetHash);
        Assert.Equal("var k = \"***\";", evidence.RedactedSnippet);
        Assert.Equal("syntax", evidence.EvidenceType);

        var scanResponse = await client.GetFromJsonAsync<ScanRunResponse>($"/api/scans/{scanId}");
        Assert.Equal("deadbeef", scanResponse!.CommitSha);
        Assert.Equal("release/1.0", scanResponse.Branch);

        var risk = await client.GetFromJsonAsync<RiskScoreResponse>($"/api/scans/{scanId}/risk-score");
        Assert.Equal("Scan", risk!.ScopeType);
        Assert.Contains("\"block\":70", risk.ThresholdsJson);
    }
}
