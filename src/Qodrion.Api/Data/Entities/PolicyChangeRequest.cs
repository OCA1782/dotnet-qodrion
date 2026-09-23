namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0075 — v6.1 bölüm 10 "Faz 2+": "policy diff + approval workflow"
/// ve "rol bazlı policy approval". Bir Reviewer (veya Admin) bir rule-toggle
/// ya da pack-activation değişikliği önerir; değişiklik hemen uygulanmaz,
/// yalnızca bu kayıt oluşur. Bir Approver (veya Admin, öneriyi yapan
/// kullanıcı hariç — four-eyes kuralı) onaylayınca değişiklik gerçekten
/// uygulanır. Admin'in mevcut doğrudan endpoint'leri (rule toggle, pack
/// activation) bu akışı atlayarak çalışmaya devam eder — bilinçli bir
/// tasarım kararı (bkz. QODR-0075 task dosyası).
/// </summary>
public class PolicyChangeRequest
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public PolicyChangeType Type { get; set; }

    /// <summary>`RuleToggle` için `RuleId`, `PackActivation` için `PolicyPackId.ToString()`.</summary>
    public required string TargetId { get; set; }

    /// <summary>`RuleToggle` için `{"isEnabled":bool,"reason":string?}`, `PackActivation` için `"{}"`.</summary>
    public required string ProposedChangeJson { get; set; }

    public PolicyChangeRequestStatus Status { get; set; } = PolicyChangeRequestStatus.Pending;

    public Guid? ProposedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public Guid? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? RejectionReason { get; set; }

    /// <summary>QODR-0116 — "Approved"a geçmek için gereken FARKLI onaylayan sayısı; varsayılan 1 (geriye dönük uyumlu).</summary>
    public int RequiredApprovalCount { get; set; } = 1;
}
