using Qodrion.Api.Risk;

namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 8.4 gate eşiklerinin (Pass/Warn/Block) tenant başına
/// yapılandırılabilir hâli (bkz. QODR-0082). Tenant başına tek kayıt —
/// `PolicyPack`'in "tenant başına tek aktif pack" MVP kararıyla tutarlı.
/// Varsayılan değerler, önceki sabit-kod eşikleriyle birebir aynıdır
/// (bkz. `Risk.GateEvaluator`); hiç özelleştirilmemiş bir tenant için
/// davranış değişmez.
/// </summary>
public class GateThresholdConfig
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public int WarnThreshold { get; set; } = GateEvaluator.DefaultWarnThreshold;
    public int BlockThreshold { get; set; } = GateEvaluator.DefaultBlockThreshold;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}
