using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class PromptRunRetentionJobTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static PromptRun MakePromptRun(Guid tenantId, DateTime createdAtUtc) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        FindingIdsJson = "[]",
        TemplateId = "ExplainFinding",
        TemplateVersion = "1",
        Model = "stub-v1",
        ContextHash = "context-hash",
        ResponseHash = "response-hash",
        CreatedAtUtc = createdAtUtc,
    };

    [Fact]
    public async Task RunOnceAsync_DeletesPromptRunsOlderThanRetention()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var oldPromptRun = MakePromptRun(tenant.Id, DateTime.UtcNow.AddDays(-100));

        db.AddRange(tenant, oldPromptRun);
        await db.SaveChangesAsync();

        var deletedCount = await PromptRunRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(90));

        Assert.Equal(1, deletedCount);
        Assert.False(await db.PromptRuns.AnyAsync(p => p.Id == oldPromptRun.Id));
    }

    [Fact]
    public async Task RunOnceAsync_DoesNotTouchPromptRunsWithinRetention()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var recentPromptRun = MakePromptRun(tenant.Id, DateTime.UtcNow.AddDays(-10));

        db.AddRange(tenant, recentPromptRun);
        await db.SaveChangesAsync();

        var deletedCount = await PromptRunRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(90));

        Assert.Equal(0, deletedCount);
        Assert.True(await db.PromptRuns.AnyAsync(p => p.Id == recentPromptRun.Id));
    }
}
