namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0122 — v6.1 §4/§9/§15 "Break-Glass": bir Approver/Admin,
/// gerekçe + süre sınırlı olarak bir Block gate kararını aşabilir. Bu
/// sistemde `GateResult` hiçbir eylemi programatik olarak engellemiyor
/// (yalnızca rapor/dashboard'da gösteriliyor) — bu yüzden "override",
/// bu Block kararının bilinçli ve denetlenebilir şekilde reddedildiğini
/// kaydeden bir denetim izidir (zorunlu `SecurityGateBypassed` audit
/// event'iyle birlikte, bkz. `RiskEndpoints`).
/// </summary>
public class GateOverride
{
    public Guid Id { get; set; }
    public Guid ScanRunId { get; set; }
    public ScanRun? ScanRun { get; set; }

    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public Guid ApproverUserId { get; set; }
    public required string Reason { get; set; }

    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
