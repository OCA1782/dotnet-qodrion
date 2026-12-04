using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Findings;
using Qodrion.Api.Remediation;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0172/0174 — Suppression/AcceptedRisk yaşam döngüsü (v6.1 §7/§13/§14) ve RollbackGuidanceShown.</summary>
public class SuppressionLifecycleTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);

    // ---------------- Süre doğrulaması (AcceptedRisk dahil) ----------------

    [Fact]
    public void ValidateExpiry_RequiresAFutureDate_WithinTheConfiguredMaximum()
    {
        var o = new GovernanceOptions();
        Assert.Null(o.ValidateExpiry(null, Now, "Suppression")); // zorunluluk çağıranda
        Assert.Equal("expiresAt must be in the future.", o.ValidateExpiry(Now, Now, "Accepted risk"));
        Assert.Equal("expiresAt must be in the future.", o.ValidateExpiry(Now.AddDays(-1), Now, "Accepted risk"));
        Assert.Null(o.ValidateExpiry(Now.AddSeconds(1), Now, "Accepted risk"));
        Assert.Null(o.ValidateExpiry(Now.AddDays(90), Now, "Accepted risk"));            // sınır dahil
        Assert.Equal("Accepted risk cannot exceed 90 days.", o.ValidateExpiry(Now.AddDays(90).AddSeconds(1), Now, "Accepted risk"));
        Assert.Equal("Suppression cannot exceed 90 days.", o.ValidateExpiry(Now.AddYears(10), Now, "Suppression"));
    }

    [Fact]
    public void ValidateExpiry_HonoursAConfiguredMaximum()
    {
        var o = new GovernanceOptions { SuppressionMaxDays = 30 };
        Assert.Null(o.ValidateExpiry(Now.AddDays(30), Now, "Suppression"));
        Assert.Equal("Suppression cannot exceed 30 days.", o.ValidateExpiry(Now.AddDays(31), Now, "Suppression"));
    }

    [Fact]
    public void GovernanceAndRetentionDefaults_MatchV61()
    {
        var g = new GovernanceOptions();
        Assert.Equal((90, 7), (g.SuppressionMaxDays, g.SuppressionExpiringNoticeDays));
        Assert.Equal(365, new RetentionOptions().SuppressionDaysAfterExpiry);
    }

    // ---------------- Günlük iş: ön bildirim, yeniden açma, kayıt temizliği ----------------

    private static async Task<(QodrionDbContext Db, Guid TenantId, Finding Finding)> SeedAsync(
        FindingLifecycleStatus status, DateTime expiresAt, DateTime? notifySentAt = null)
    {
        var db = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "A" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "P", LocalPathHash = "h" };
        var scan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var finding = new Finding
        {
            Id = Guid.NewGuid(), ScanRunId = scan.Id, RuleId = "R", Title = "t", Category = FindingCategory.Security, Severity = FindingSeverity.High,
            Confidence = FindingConfidence.High, FilePath = "a.cs", EvidenceType = "x", AnalyzerName = "A", AnalyzerVersion = "1", LifecycleStatus = status,
        };
        db.AddRange(tenant, project, scan, finding, new Suppression
        {
            Id = Guid.NewGuid(), FindingId = finding.Id, Reason = "r", ExpiresAt = expiresAt, ApproverId = Guid.NewGuid(),
            NotifySentAt = notifySentAt, CreatedAtUtc = Now.AddDays(-30),
        });
        await db.SaveChangesAsync();
        return (db, tenant.Id, finding);
    }

    [Theory]
    [InlineData(FindingLifecycleStatus.Suppressed)]
    [InlineData(FindingLifecycleStatus.AcceptedRisk)]
    public async Task ExpiringSoon_WritesOneSuppressionExpiringEvent_AndMarksNotifySentAt_WithoutReopening(FindingLifecycleStatus status)
    {
        var (db, tenantId, finding) = await SeedAsync(status, Now.AddDays(3));

        var reopened = await SuppressionExpiryJob.RunOnceAsync(db, new AuditLogger(db), default, Now);
        var reopenedAgain = await SuppressionExpiryJob.RunOnceAsync(db, new AuditLogger(db), default, Now.AddHours(1)); // ikinci tur: tekrar bildirme

        Assert.Equal(0, reopened + reopenedAgain);
        Assert.Equal(status, (await db.Findings.FindAsync(finding.Id))!.LifecycleStatus);
        var events = await db.AuditLogs.Where(a => a.Action == "SuppressionExpiring").ToListAsync();
        var single = Assert.Single(events);                                       // idempotent
        Assert.Equal(tenantId, single.TenantId);
        Assert.Equal(finding.Id.ToString(), single.EntityId);
        Assert.Contains("\"DaysLeft\":3", single.MetadataJson);
        Assert.Equal(Now, (await db.Suppressions.SingleAsync()).NotifySentAt);
    }

    [Fact]
    public async Task NotYetInTheNoticeWindow_OrAlreadyNotified_WritesNothing()
    {
        var (farDb, _, _) = await SeedAsync(FindingLifecycleStatus.Suppressed, Now.AddDays(30));
        await SuppressionExpiryJob.RunOnceAsync(farDb, new AuditLogger(farDb), default, Now);
        Assert.Empty(await farDb.AuditLogs.ToListAsync());
        Assert.Null((await farDb.Suppressions.SingleAsync()).NotifySentAt);

        var (doneDb, _, _) = await SeedAsync(FindingLifecycleStatus.Suppressed, Now.AddDays(2), notifySentAt: Now.AddDays(-1));
        await SuppressionExpiryJob.RunOnceAsync(doneDb, new AuditLogger(doneDb), default, Now);
        Assert.Empty(await doneDb.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task NoticeWindow_IsConfigurable_AndTheBoundaryIsInclusive()
    {
        var (db, _, _) = await SeedAsync(FindingLifecycleStatus.AcceptedRisk, Now.AddDays(10));
        await SuppressionExpiryJob.RunOnceAsync(db, new AuditLogger(db), default, Now, new GovernanceOptions { SuppressionExpiringNoticeDays = 10 });
        Assert.Single(await db.AuditLogs.Where(a => a.Action == "SuppressionExpiring").ToListAsync()); // tam sınır: bildirilir

        var (db2, _, _) = await SeedAsync(FindingLifecycleStatus.AcceptedRisk, Now.AddDays(10).AddMinutes(1));
        await SuppressionExpiryJob.RunOnceAsync(db2, new AuditLogger(db2), default, Now, new GovernanceOptions { SuppressionExpiringNoticeDays = 10 });
        Assert.Empty(await db2.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task Expired_ReopensTheFinding_ExactlyAsBefore()
    {
        var (db, _, finding) = await SeedAsync(FindingLifecycleStatus.AcceptedRisk, Now.AddMinutes(-1));

        var reopened = await SuppressionExpiryJob.RunOnceAsync(db, new AuditLogger(db), default, Now);

        Assert.Equal(1, reopened);
        Assert.Equal(FindingLifecycleStatus.Reopened, (await db.Findings.FindAsync(finding.Id))!.LifecycleStatus);
        Assert.Contains(await db.AuditLogs.ToListAsync(), a => a.Action == "FindingStatusChanged" && a.MetadataJson!.Contains("SuppressionExpired"));
    }

    [Fact]
    public async Task SuppressionRecords_AreDeletedOnlyAfterExpiryPlus365Days_AndNothingElseIsDeleted()
    {
        // Bitişten 366 gün geçmiş (Reopened bulgunun eski kaydı) → silinir; bulgu ve audit kalır.
        var (db, _, finding) = await SeedAsync(FindingLifecycleStatus.Reopened, Now.AddDays(-366));
        db.AuditLogs.Add(new AuditLog { Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), Action = "Eski", EntityType = "X", EntityId = "1" });
        await db.SaveChangesAsync();

        await SuppressionExpiryJob.RunOnceAsync(db, new AuditLogger(db), default, Now);

        Assert.Empty(await db.Suppressions.ToListAsync());
        Assert.NotNull(await db.Findings.FindAsync(finding.Id));
        Assert.Single(await db.AuditLogs.ToListAsync());

        // 364 gün: henüz saklama süresi içinde
        var (db2, _, _) = await SeedAsync(FindingLifecycleStatus.Reopened, Now.AddDays(-364));
        await SuppressionExpiryJob.RunOnceAsync(db2, new AuditLogger(db2), default, Now);
        Assert.Single(await db2.Suppressions.ToListAsync());

        // yapılandırılabilir
        var (db3, _, _) = await SeedAsync(FindingLifecycleStatus.Reopened, Now.AddDays(-31));
        await SuppressionExpiryJob.RunOnceAsync(db3, new AuditLogger(db3), default, Now, retention: new RetentionOptions { SuppressionDaysAfterExpiry = 30 });
        Assert.Empty(await db3.Suppressions.ToListAsync());
    }

    // ---------------- RollbackGuidanceShown ----------------

    private static async Task<(HttpClient Client, CustomWebApplicationFactory Factory, Guid TenantId)> AdminAsync()
    {
        var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin", new FirstAdminSetupRequest("Qodrion Local", "Admin", "admin", "Str0ngP@ssw0rd!"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"))).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        using var scope = factory.Services.CreateScope();
        var tenantId = (await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().Tenants.FirstAsync()).Id;
        return (client, factory, tenantId);
    }

    private static async Task<Guid> SeedPatchRunAsync(CustomWebApplicationFactory factory, Guid tenantId, PatchRunStatus status, string? diffRef)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenantId, FindingIdsJson = "[]", Status = RemediationPlanStatus.Approved };
        var run = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = status, DiffRef = diffRef };
        db.AddRange(plan, run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    [Fact]
    public async Task RollbackGuidance_ForASuccessfulDryRun_ReturnsManualSteps_AndWritesTheAuditEvent()
    {
        var (client, factory, tenantId) = await AdminAsync();
        using var _ = factory;
        var runId = await SeedPatchRunAsync(factory, tenantId, PatchRunStatus.DryRunSucceeded, "/tmp/x.diff");

        var response = await client.PostAsync($"/api/patch-runs/{runId}/rollback-guidance", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<RollbackGuidanceResponse>();
        Assert.False(body!.AutoRevert);                                   // v6.1: otomatik geri alma YOK
        Assert.Equal(runId, body.PatchRunId);
        Assert.Contains(body.Steps, s => s.Contains("git apply -R"));
        Assert.Contains(body.Steps, s => s.Contains("git branch -D"));

        using var scope = factory.Services.CreateScope();
        var audit = await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().AuditLogs.SingleAsync(a => a.Action == "RollbackGuidanceShown");
        Assert.Equal(runId.ToString(), audit.EntityId);
        Assert.Equal("PatchRun", audit.EntityType);
        Assert.Equal(tenantId, audit.TenantId);
        Assert.NotNull(audit.ActorId);
    }

    [Theory]
    [InlineData(PatchRunStatus.Queued, "/tmp/x.diff")]
    [InlineData(PatchRunStatus.DryRunFailed, null)]
    [InlineData(PatchRunStatus.DryRunSucceeded, null)]     // diff üretilmemiş
    public async Task RollbackGuidance_WithoutAGeneratedDiff_Is409_AndWritesNoAuditEvent(PatchRunStatus status, string? diffRef)
    {
        var (client, factory, tenantId) = await AdminAsync();
        using var _ = factory;
        var runId = await SeedPatchRunAsync(factory, tenantId, status, diffRef);

        var response = await client.PostAsync($"/api/patch-runs/{runId}/rollback-guidance", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().AuditLogs.AnyAsync(a => a.Action == "RollbackGuidanceShown"));
    }

    [Fact]
    public async Task RollbackGuidance_IsTenantIsolated_UnknownOrForeignPatchRuns_Return404()
    {
        var (client, factory, _) = await AdminAsync();
        using var _f = factory;
        var foreignRun = await SeedPatchRunAsync(factory, Guid.NewGuid(), PatchRunStatus.DryRunSucceeded, "/tmp/x.diff"); // başka tenant

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/patch-runs/{foreignRun}/rollback-guidance", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/patch-runs/{Guid.NewGuid()}/rollback-guidance", null)).StatusCode);
    }

    [Fact]
    public void RollbackGuidance_IsAStaticManualProcedure_WithoutAnyUserData()
    {
        var id = Guid.NewGuid();
        var guidance = RollbackGuidance.For(id);
        Assert.False(guidance.AutoRevert);
        Assert.Equal(id, guidance.PatchRunId);
        Assert.DoesNotContain(guidance.Steps, s => s.Contains(id.ToString()));
    }
}
