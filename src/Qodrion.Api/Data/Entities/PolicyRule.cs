namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 10 — "Rule enable/disable: Sınırlı. Sadece Admin; riskli
/// rule disable için reason + audit zorunlu." `RuleJson`, kuralın
/// Category/Severity/Title bilgisinin Api'ye ait bağımsız bir kopyasıdır
/// (Worker'ın `RuleCatalog`'una referans verilmez — bkz.
/// `Policies/BuiltInRuleCatalog.cs`).
/// </summary>
public class PolicyRule
{
    public Guid Id { get; set; }
    public Guid PolicyPackId { get; set; }
    public PolicyPack? PolicyPack { get; set; }

    public required string RuleId { get; set; }
    public required string RuleJson { get; set; }

    public bool IsEnabled { get; set; } = true;
    public string? DisabledReason { get; set; }
    public DateTime? DisabledAtUtc { get; set; }
    public Guid? DisabledByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
