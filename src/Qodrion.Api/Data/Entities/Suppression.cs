namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 8.5 — bir Finding'in AcceptedRisk veya Suppressed durumuna
/// geçişini kaydeder (gerekçe + son kullanma tarihi + onaylayan). Bir
/// Finding, yaşam döngüsü boyunca birden fazla Suppression kaydına sahip
/// olabilir (ör. süresi dolup Reopened olduktan sonra tekrar Suppressed
/// edilebilir); en güncel kayıt `CreatedAtUtc`'ye göre belirlenir.
/// </summary>
public class Suppression
{
    public Guid Id { get; set; }
    public Guid FindingId { get; set; }
    public Finding? Finding { get; set; }

    public required string Reason { get; set; }
    public DateTime ExpiresAt { get; set; }
    public Guid ApproverId { get; set; }
    public DateTime? NotifySentAt { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
