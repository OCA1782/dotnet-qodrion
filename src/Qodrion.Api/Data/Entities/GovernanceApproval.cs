namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0116 — "N-of-M" onay akışı: bir `PolicyChangeRequest` veya
/// `RemediationPlan`, yalnızca kendi `RequiredApprovalCount` alanında
/// belirtilen sayıda FARKLI kullanıcı onayladığında gerçekten
/// `Approved`'a geçer. Bu tablo, iki türü ortak bir discriminator
/// (`EntityType`) ile paylaşır — ayrı iki join tablosu yerine (iki
/// gerçek çağıran site zaten var, bu bir varsayımsal genelleme değil).
/// </summary>
public class GovernanceApproval
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public GovernanceEntityType EntityType { get; set; }
    public Guid EntityId { get; set; }

    public Guid? ApproverUserId { get; set; }
    public DateTime ApprovedAtUtc { get; set; } = DateTime.UtcNow;
}
