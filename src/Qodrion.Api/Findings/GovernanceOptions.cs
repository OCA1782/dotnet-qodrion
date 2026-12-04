namespace Qodrion.Api.Findings;

/// <summary>
/// QODR-0172/0174 — v6.1 §7/§14: Suppression/AcceptedRisk kayıtları SÜRELİDİR. Varsayılanlar v6.1 değerleri; ihtiyaç halinde
/// <c>Governance:*</c> ile değiştirilir (pozitif olmalı — açılışta doğrulanır).
/// </summary>
public class GovernanceOptions
{
    public const string SectionName = "Governance";

    /// <summary>Suppression ve AcceptedRisk için en uzun süre (gün). v6.1: "Max 90 gün".</summary>
    public int SuppressionMaxDays { get; set; } = 90;

    /// <summary>Süresi bu kadar gün içinde dolacak kayıtlar için bir kez <c>SuppressionExpiring</c> olayı yazılır.</summary>
    public int SuppressionExpiringNoticeDays { get; set; } = 7;

    /// <summary>
    /// Bir bulgunun risk kabulü/susturması için istenen bitiş tarihini doğrular; geçerliyse null döner.
    /// <paramref name="kind"/>: "Suppression" veya "Accepted risk" (mesajlarda kullanılır).
    /// </summary>
    public string? ValidateExpiry(DateTime? expiresAt, DateTime nowUtc, string kind)
    {
        if (expiresAt is null)
        {
            return null; // gerekçe/süre zorunluluğu çağıranda ayrıca denetlenir
        }

        if (expiresAt.Value <= nowUtc)
        {
            return "expiresAt must be in the future.";
        }

        if (expiresAt.Value > nowUtc.AddDays(SuppressionMaxDays))
        {
            return $"{kind} cannot exceed {SuppressionMaxDays} days.";
        }

        return null;
    }
}
