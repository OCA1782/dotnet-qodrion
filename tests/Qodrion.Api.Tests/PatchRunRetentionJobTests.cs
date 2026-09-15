using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Remediation;
using Xunit;

namespace Qodrion.Api.Tests;

public class PatchRunRetentionJobTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static async Task<Guid> SeedRemediationPlanAsync(QodrionDbContext db)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var plan = new RemediationPlan
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            FindingIdsJson = "[]",
            Status = RemediationPlanStatus.Approved,
        };

        db.AddRange(tenant, plan);
        await db.SaveChangesAsync();
        return plan.Id;
    }

    [Fact]
    public async Task RunOnceAsync_DeletesPatchRunsOlderThanRetention_IncludingDiffFile()
    {
        await using var db = CreateContext();
        var planId = await SeedRemediationPlanAsync(db);

        var tempFile = Path.GetTempFileName();
        await File.WriteAllTextAsync(tempFile, "old diff content");

        var oldPatchRun = new PatchRun
        {
            Id = Guid.NewGuid(),
            RemediationPlanId = planId,
            Status = PatchRunStatus.DryRunSucceeded,
            DiffRef = tempFile,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-200),
        };

        db.PatchRuns.Add(oldPatchRun);
        await db.SaveChangesAsync();

        try
        {
            var deletedCount = await PatchRunRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(180));

            Assert.Equal(1, deletedCount);
            Assert.False(await db.PatchRuns.AnyAsync(p => p.Id == oldPatchRun.Id));
            Assert.False(File.Exists(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task RunOnceAsync_DoesNotTouchPatchRunsWithinRetention()
    {
        await using var db = CreateContext();
        var planId = await SeedRemediationPlanAsync(db);

        var recentPatchRun = new PatchRun
        {
            Id = Guid.NewGuid(),
            RemediationPlanId = planId,
            Status = PatchRunStatus.DryRunSucceeded,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-10),
        };

        db.PatchRuns.Add(recentPatchRun);
        await db.SaveChangesAsync();

        var deletedCount = await PatchRunRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(180));

        Assert.Equal(0, deletedCount);
        Assert.True(await db.PatchRuns.AnyAsync(p => p.Id == recentPatchRun.Id));
    }

    [Fact]
    public async Task RunOnceAsync_WithNoDiffRef_DeletesRowWithoutThrowing()
    {
        await using var db = CreateContext();
        var planId = await SeedRemediationPlanAsync(db);

        var oldPatchRun = new PatchRun
        {
            Id = Guid.NewGuid(),
            RemediationPlanId = planId,
            Status = PatchRunStatus.Queued,
            DiffRef = null,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-181),
        };

        db.PatchRuns.Add(oldPatchRun);
        await db.SaveChangesAsync();

        var deletedCount = await PatchRunRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(180));

        Assert.Equal(1, deletedCount);
        Assert.False(await db.PatchRuns.AnyAsync(p => p.Id == oldPatchRun.Id));
    }
}
