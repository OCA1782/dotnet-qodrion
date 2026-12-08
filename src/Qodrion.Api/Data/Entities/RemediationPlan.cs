namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 11 — "Kontrollü remediation": yalnızca düşük riskli ve
/// kullanıcı onaylı patch/diff çıktısı üretilir. Bir plan, birden fazla
/// dry-run denemesine (`PatchRun`) sahip olabilir (ör. reddedilip
/// yeniden gönderilme senaryosu).
/// </summary>
public class RemediationPlan
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string FindingIdsJson { get; set; }
    public string Strategy { get; set; } = "AutoTemplate";

    public RemediationPlanStatus Status { get; set; } = RemediationPlanStatus.PendingApproval;
    public string? RejectionReason { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }

    /// <summary>QODR-0116 — "Approved"a geçmek için gereken FARKLI onaylayan sayısı; varsayılan 1 (geriye dönük uyumlu).</summary>
    public int RequiredApprovalCount { get; set; } = 1;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Araç kodu commit/push ETMEZ; değişikliği geliştirici kendi deposunda uygular. Bu alanlar, geliştiricinin
    /// "uyguladım" bildirimini (commit/dal/not) ve zamanını kayıt altına alır. Bulguyu Fixed yapan, sonraki tarama doğrulamasıdır.
    /// </summary>
    public Guid? AppliedByUserId { get; set; }
    public DateTime? AppliedAtUtc { get; set; }
    public string? AppliedCommitRef { get; set; }
    public string? AppliedBranch { get; set; }
    public string? AppliedNote { get; set; }

    public ICollection<PatchRun> PatchRuns { get; set; } = new List<PatchRun>();
}
