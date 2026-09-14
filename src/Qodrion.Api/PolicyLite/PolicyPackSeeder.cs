using System.Text.Json;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.PolicyLite;

public static class PolicyPackSeeder
{
    public const string BuiltInPackName = "Qodrion Built-in";
    public const string BuiltInPackVersion = "1.0";

    /// <summary>
    /// Verilen tenant için built-in policy pack'i (tüm kurallar
    /// `IsEnabled=true`) oluşturup `db`'ye ekler. `SaveChangesAsync`
    /// çağırmaz — çağıran taraf (first-admin-setup akışı), tenant/admin
    /// oluşturmayla aynı, tek bir atomik `SaveChangesAsync` içine alır.
    /// </summary>
    public static void SeedBuiltInPack(QodrionDbContext db, Guid tenantId)
    {
        var pack = new PolicyPack
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = BuiltInPackName,
            Version = BuiltInPackVersion,
            IsActive = true,
        };

        db.PolicyPacks.Add(pack);

        foreach (var rule in BuiltInRuleCatalog.All)
        {
            db.PolicyRules.Add(new PolicyRule
            {
                Id = Guid.NewGuid(),
                PolicyPackId = pack.Id,
                RuleId = rule.RuleId,
                RuleJson = JsonSerializer.Serialize(rule),
                IsEnabled = true,
            });
        }
    }
}
