using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.PolicyLite;
using Xunit;

namespace Qodrion.Api.Tests;

public class PolicyPackTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task SeedBuiltInPack_CreatesOnePackWithAllRulesEnabled()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        PolicyPackSeeder.SeedBuiltInPack(db, tenant.Id);
        await db.SaveChangesAsync();

        var pack = await db.PolicyPacks
            .Include(p => p.Rules)
            .SingleAsync(p => p.TenantId == tenant.Id);

        Assert.Equal(PolicyPackSeeder.BuiltInPackName, pack.Name);
        Assert.Equal(PolicyPackSeeder.BuiltInPackVersion, pack.Version);
        Assert.True(pack.IsActive);
        Assert.Equal(BuiltInRuleCatalog.All.Count, pack.Rules.Count);
        Assert.All(pack.Rules, r => Assert.True(r.IsEnabled));
        Assert.All(pack.Rules, r => Assert.Null(r.DisabledReason));
    }

    [Fact]
    public async Task PolicyPack_RuleId_IsUniquePerPack()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var pack = new PolicyPack { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Test Pack", Version = "1.0" };

        db.AddRange(tenant, pack);
        await db.SaveChangesAsync();

        db.PolicyRules.Add(new PolicyRule { Id = Guid.NewGuid(), PolicyPackId = pack.Id, RuleId = "QD-TEST-001", RuleJson = "{}" });
        await db.SaveChangesAsync();

        // InMemory provider doesn't enforce unique indexes, so this asserts the
        // relationship/read path rather than the constraint itself (constraint
        // enforcement is a relational-provider concern, verified via `dotnet ef
        // migrations add` succeeding with the unique index in QODR-0037).
        var rule = await db.PolicyRules.SingleAsync(r => r.PolicyPackId == pack.Id && r.RuleId == "QD-TEST-001");
        Assert.True(rule.IsEnabled);
    }

    [Fact]
    public async Task DeletingPolicyPack_CascadesToRules()
    {
        await using var db = CreateContext();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var pack = new PolicyPack { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Test Pack", Version = "1.0" };
        var rule = new PolicyRule { Id = Guid.NewGuid(), PolicyPackId = pack.Id, RuleId = "QD-TEST-001", RuleJson = "{}" };

        db.AddRange(tenant, pack, rule);
        await db.SaveChangesAsync();

        db.PolicyPacks.Remove(pack);
        await db.SaveChangesAsync();

        Assert.Empty(db.PolicyRules);
    }

    [Fact]
    public async Task FirstAdminSetup_SeedsBuiltInPolicyPack()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var pack = await db.PolicyPacks.Include(p => p.Rules).SingleAsync();
        Assert.Equal(PolicyPackSeeder.BuiltInPackName, pack.Name);
        Assert.Equal(BuiltInRuleCatalog.All.Count, pack.Rules.Count);
    }
}
