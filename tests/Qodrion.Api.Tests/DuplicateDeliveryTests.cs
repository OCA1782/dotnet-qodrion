using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0160 — outbox/RabbitMQ teslimi "en az bir kez"dir; bu yüzden aynı sonuç mesajı iki kez
/// gelirse sistem durumu bozulmamalıdır (bulgular çiftlenmez, ilk sonuç ezilmez).
/// </summary>
public class DuplicateDeliveryTests
{
    private static QodrionDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task ScanCompleted_DeliveredTwice_PersistsFindingsAndRiskScoreOnlyOnce()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning };
        db.AddRange(tenant, project, scanRun);
        await db.SaveChangesAsync();
        var message = new ScanCompleted(scanRun.Id, project.Id, "Completed", null, null,
        [
            new ScanFindingMessage("QD-DOTNET-SEC-001", "Hardcoded secret", "Security", "Critical", "High",
                "src/Settings.cs", 5, 5, "redacted", "hash", "GitleaksSecretScanner", "1.0.0", null),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);
        var finishedAt = (await db.ScanRuns.FindAsync(scanRun.Id))!.FinishedAtUtc;
        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        Assert.Single(await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync());
        Assert.Single(await db.RiskScores.Where(r => r.ScanRunId == scanRun.Id).ToListAsync());
        Assert.Single(await db.RawAnalyzerOutputs.Where(r => r.ScanRunId == scanRun.Id).ToListAsync());
        Assert.Equal(finishedAt, (await db.ScanRuns.FindAsync(scanRun.Id))!.FinishedAtUtc);
    }

    [Theory]
    [InlineData(ScanStatus.Completed)]
    [InlineData(ScanStatus.PartialCompleted)]
    [InlineData(ScanStatus.Failed)]
    public async Task ScanCompleted_ForAlreadyFinishedScan_IsIgnored(ScanStatus terminal)
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = terminal };
        db.AddRange(tenant, project, scanRun);
        await db.SaveChangesAsync();

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance,
            new ScanCompleted(scanRun.Id, project.Id, "Failed", null, null, []), CancellationToken.None);

        Assert.Equal(terminal, (await db.ScanRuns.FindAsync(scanRun.Id))!.Status);
    }

    [Fact]
    public async Task RemediationDryRunCompleted_DeliveredTwice_KeepsTheFirstResult()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenant.Id, FindingIdsJson = "[]", Status = RemediationPlanStatus.Approved };
        var patchRun = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.Queued };
        db.AddRange(tenant, plan, patchRun);
        await db.SaveChangesAsync();
        var storageRoot = Path.Combine(Path.GetTempPath(), "qodrion-tests-dup-" + Guid.NewGuid());
        try
        {
            await RemediationResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance,
                new RemediationDryRunCompleted(patchRun.Id, "DryRunSucceeded", "--- ilk\n", null), storageRoot, CancellationToken.None);
            await RemediationResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance,
                new RemediationDryRunCompleted(patchRun.Id, "DryRunFailed", "--- ikinci\n", "hata"), storageRoot, CancellationToken.None);

            var reloaded = await db.PatchRuns.FindAsync(patchRun.Id);
            Assert.Equal(PatchRunStatus.DryRunSucceeded, reloaded!.Status);
            Assert.Null(reloaded.ValidationDiagnostics);
            Assert.Equal("--- ilk\n", await File.ReadAllTextAsync(reloaded.DiffRef!));
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }
    }
}
