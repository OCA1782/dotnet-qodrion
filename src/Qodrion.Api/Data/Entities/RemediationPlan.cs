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

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<PatchRun> PatchRuns { get; set; } = new List<PatchRun>();
}
