using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class PromptRunTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task PromptRun_PersistsAndLoadsWithTenantRelationship()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var promptRun = new PromptRun
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            FindingIdsJson = "[\"" + Guid.NewGuid() + "\"]",
            TemplateId = "ExplainFinding",
            TemplateVersion = "1",
            Model = "stub-v1",
            TokenCount = 42,
            ContextHash = "context-hash",
            ResponseHash = "response-hash",
            RedactionApplied = true,
        };

        db.AddRange(tenant, promptRun);
        await db.SaveChangesAsync();

        var reloaded = await db.PromptRuns
            .AsNoTracking()
            .Include(p => p.Tenant)
            .SingleAsync(p => p.Id == promptRun.Id);

        Assert.Equal(tenant.Id, reloaded.Tenant!.Id);
        Assert.Equal("ExplainFinding", reloaded.TemplateId);
        Assert.Equal(PromptRunStatus.Ok, reloaded.Status);
        Assert.True(reloaded.RedactionApplied);
    }

    [Fact]
    public async Task DeletingTenant_CascadesToPromptRuns()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var promptRun = new PromptRun
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            FindingIdsJson = "[]",
            TemplateId = "ExplainFinding",
            TemplateVersion = "1",
            Model = "stub-v1",
            ContextHash = "context-hash",
            ResponseHash = "response-hash",
        };

        db.AddRange(tenant, promptRun);
        await db.SaveChangesAsync();

        db.Tenants.Remove(tenant);
        await db.SaveChangesAsync();

        Assert.Empty(db.PromptRuns);
    }
}
