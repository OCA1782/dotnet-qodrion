using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class RemediationEntityTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task RemediationPlan_CanHaveMultiplePatchRuns()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var plan = new RemediationPlan
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            FindingIdsJson = "[]",
            Status = RemediationPlanStatus.Approved,
        };
        var firstAttempt = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.DryRunFailed };
        var secondAttempt = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id, Status = PatchRunStatus.DryRunSucceeded };

        db.AddRange(tenant, plan, firstAttempt, secondAttempt);
        await db.SaveChangesAsync();

        var reloaded = await db.RemediationPlans
            .AsNoTracking()
            .Include(p => p.PatchRuns)
            .SingleAsync(p => p.Id == plan.Id);

        Assert.Equal(2, reloaded.PatchRuns.Count);
        Assert.Contains(reloaded.PatchRuns, p => p.Status == PatchRunStatus.DryRunSucceeded);
    }

    [Fact]
    public async Task DeletingRemediationPlan_CascadesToPatchRuns()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenant.Id, FindingIdsJson = "[]" };
        var patchRun = new PatchRun { Id = Guid.NewGuid(), RemediationPlanId = plan.Id };

        db.AddRange(tenant, plan, patchRun);
        await db.SaveChangesAsync();

        db.RemediationPlans.Remove(plan);
        await db.SaveChangesAsync();

        Assert.Empty(db.PatchRuns);
    }

    [Fact]
    public async Task RemediationPlan_DefaultsToPendingApproval()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var plan = new RemediationPlan { Id = Guid.NewGuid(), TenantId = tenant.Id, FindingIdsJson = "[]" };

        db.AddRange(tenant, plan);
        await db.SaveChangesAsync();

        var reloaded = await db.RemediationPlans.SingleAsync(p => p.Id == plan.Id);
        Assert.Equal(RemediationPlanStatus.PendingApproval, reloaded.Status);
        Assert.Null(reloaded.ApprovedAtUtc);
        Assert.Null(reloaded.RejectionReason);
    }
}
