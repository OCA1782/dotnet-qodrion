using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

public class RemediationResultConsumerTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static async Task<(RemediationPlan plan, PatchRun patchRun)> SeedApprovedPlanWithPatchRunAsync(QodrionDbContext db)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var plan = new RemediationPlan
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            FindingIdsJson = "[]",
            Status = RemediationPlanStatus.Approved,
        };
        var patchRun = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.Queued };

        db.AddRange(tenant, plan, patchRun);
        await db.SaveChangesAsync();

        return (plan, patchRun);
    }

    [Fact]
    public async Task HandleMessageAsync_SuccessfulDryRun_UpdatesStatus_WritesDiffFile_AndLogsAudit()
    {
        await using var db = CreateContext();
        var (plan, patchRun) = await SeedApprovedPlanWithPatchRunAsync(db);
        var storageRoot = Path.Combine(Path.GetTempPath(), "qodrion-tests-remediation-unit-" + Guid.NewGuid());

        try
        {
            var message = new RemediationDryRunCompleted(patchRun.Id, "DryRunSucceeded", "--- a\n+++ b\n", null);

            await RemediationResultConsumer.HandleMessageAsync(
                db, new AuditLogger(db), NullLogger.Instance, message, storageRoot, CancellationToken.None);

            var reloaded = await db.PatchRuns.FindAsync(patchRun.Id);
            Assert.Equal(PatchRunStatus.DryRunSucceeded, reloaded!.Status);
            Assert.NotNull(reloaded.CompletedAtUtc);
            Assert.NotNull(reloaded.DiffRef);
            Assert.True(File.Exists(reloaded.DiffRef));
            Assert.Equal("--- a\n+++ b\n", await File.ReadAllTextAsync(reloaded.DiffRef!));

            var auditLogs = await db.AuditLogs.Where(a => a.EntityId == patchRun.Id.ToString()).ToListAsync();
            Assert.Contains(auditLogs, a => a.Action == "DryRunCompleted");
            Assert.Contains(auditLogs, a => a.Action == "PatchGenerated");
        }
        finally
        {
            if (Directory.Exists(storageRoot))
            {
                Directory.Delete(storageRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task HandleMessageAsync_StoresTheBuildOutcomeAndBranchSuggestion_AndExposesThemInTheResponse()
    {
        await using var db = CreateContext();
        var (_, patchRun) = await SeedApprovedPlanWithPatchRunAsync(db);
        var storageRoot = Path.Combine(Path.GetTempPath(), "qodrion-tests-remediation-unit-" + Guid.NewGuid());

        try
        {
            var message = new RemediationDryRunCompleted(patchRun.Id, "DryRunSucceeded", "--- a\n+++ b\n", null, "Passed", "git checkout -b qodrion/fix-abc");

            await RemediationResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, storageRoot, CancellationToken.None);

            var reloaded = await db.PatchRuns.FindAsync(patchRun.Id);
            Assert.Equal("Passed", reloaded!.BuildOutcome);
            Assert.Equal("git checkout -b qodrion/fix-abc", reloaded.BranchSuggestion);
            var response = await Qodrion.Api.Remediation.PatchRunEndpoints.ToResponseAsync(reloaded);
            Assert.Equal("Passed", response.BuildOutcome);
            Assert.Equal("git checkout -b qodrion/fix-abc", response.BranchSuggestion);
        }
        finally
        {
            if (Directory.Exists(storageRoot))
            {
                Directory.Delete(storageRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task HandleMessageAsync_ABuildFailure_IsAFailedDryRun_AndTheOutcomeIsAuditedAndKept()
    {
        await using var db = CreateContext();
        var (_, patchRun) = await SeedApprovedPlanWithPatchRunAsync(db);

        await RemediationResultConsumer.HandleMessageAsync(
            db, new AuditLogger(db), NullLogger.Instance,
            new RemediationDryRunCompleted(patchRun.Id, "DryRunFailed", null, "error CS0103", "BuildFailed"),
            Path.Combine(Path.GetTempPath(), "qodrion-unused"), CancellationToken.None);

        var reloaded = await db.PatchRuns.FindAsync(patchRun.Id);
        Assert.Equal(PatchRunStatus.DryRunFailed, reloaded!.Status);
        Assert.Equal("BuildFailed", reloaded.BuildOutcome);
        Assert.Null(reloaded.BranchSuggestion);
        var audit = Assert.Single(await db.AuditLogs.Where(a => a.Action == "DryRunFailed").ToListAsync());
        Assert.Contains("BuildFailed", audit.MetadataJson);
    }

    [Fact]
    public async Task HandleMessageAsync_OldWorkerMessagesWithoutTheNewFields_StillWork()
    {
        await using var db = CreateContext();
        var (_, patchRun) = await SeedApprovedPlanWithPatchRunAsync(db);

        await RemediationResultConsumer.HandleMessageAsync(
            db, new AuditLogger(db), NullLogger.Instance,
            System.Text.Json.JsonSerializer.Deserialize<RemediationDryRunCompleted>("{\"PatchRunId\":\"" + patchRun.Id + "\",\"Status\":\"DryRunFailed\",\"DiffText\":null,\"ValidationDiagnostics\":\"x\"}")!,
            Path.Combine(Path.GetTempPath(), "qodrion-unused"), CancellationToken.None);

        var reloaded = await db.PatchRuns.FindAsync(patchRun.Id);
        Assert.Null(reloaded!.BuildOutcome);
        Assert.Equal(PatchRunStatus.DryRunFailed, reloaded.Status);
    }

    [Fact]
    public async Task HandleMessageAsync_FailedDryRun_NeverReportsSucceeded_AndLogsDryRunFailed()
    {
        await using var db = CreateContext();
        var (plan, patchRun) = await SeedApprovedPlanWithPatchRunAsync(db);
        var storageRoot = Path.Combine(Path.GetTempPath(), "qodrion-tests-remediation-unit-" + Guid.NewGuid());

        var message = new RemediationDryRunCompleted(patchRun.Id, "DryRunFailed", null, "[QD-DOTNET-SEC-001] src/Settings.cs: syntax error");

        await RemediationResultConsumer.HandleMessageAsync(
            db, new AuditLogger(db), NullLogger.Instance, message, storageRoot, CancellationToken.None);

        var reloaded = await db.PatchRuns.FindAsync(patchRun.Id);
        Assert.Equal(PatchRunStatus.DryRunFailed, reloaded!.Status);
        Assert.Null(reloaded.DiffRef);
        Assert.Equal("[QD-DOTNET-SEC-001] src/Settings.cs: syntax error", reloaded.ValidationDiagnostics);

        var auditLogs = await db.AuditLogs.Where(a => a.EntityId == patchRun.Id.ToString()).ToListAsync();
        Assert.Contains(auditLogs, a => a.Action == "DryRunFailed");
        Assert.DoesNotContain(auditLogs, a => a.Action is "DryRunCompleted" or "PatchGenerated");
    }

    [Fact]
    public async Task HandleMessageAsync_UnknownPatchRunId_DoesNothing()
    {
        await using var db = CreateContext();
        var message = new RemediationDryRunCompleted(Guid.NewGuid(), "DryRunSucceeded", "diff", null);

        await RemediationResultConsumer.HandleMessageAsync(
            db, new AuditLogger(db), NullLogger.Instance, message, Path.GetTempPath(), CancellationToken.None);

        Assert.Empty(await db.AuditLogs.ToListAsync());
    }
}
