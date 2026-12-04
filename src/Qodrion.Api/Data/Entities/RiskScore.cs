namespace Qodrion.Api.Data.Entities;

public class RiskScore
{
    public Guid Id { get; set; }
    public Guid ScanRunId { get; set; }
    public ScanRun? ScanRun { get; set; }

    /// <summary>0-100 aralığında toplam risk skoru (v6.1 bölüm 8.1).</summary>
    public int OverallScore { get; set; }

    /// <summary>Faktör kırılımı + Legacy Obsolescence Index (QODR-0027/0028).</summary>
    public string? FactorsJson { get; set; }

    public GateResult GateResult { get; set; }

    /// <summary>QODR-0171 — v6.1 <c>scope_type</c>: skorun kapsamı. Şimdilik yalnız "Scan" (scan geneli); modül/kategori kapsamları için rezerve.</summary>
    public string ScopeType { get; set; } = ScopeTypes.Scan;

    /// <summary>v6.1 <c>scope_id</c>: "Scan" kapsamında <see cref="ScanRunId"/>.</summary>
    public Guid? ScopeId { get; set; }

    /// <summary>
    /// QODR-0171 — v6.1 <c>thresholds_json</c>: gate kararının HESAPLANDIĞI eşikler ({warn, block, criticalSecurityAutoBlock,
    /// source: default|tenant}); eşikler sonradan değişse de bu skorun nasıl yorumlandığı denetlenebilir kalır.
    /// </summary>
    public string? ThresholdsJson { get; set; }

    /// <summary>QODR-0173 — beş gate'in ayrı kararları (JSON: [{gate,result,reason}]); <see cref="GateResult"/> bunların en kötüsüdür.</summary>
    public string? GatesJson { get; set; }

    /// <summary>QODR-0173 — kategori bazlı skor (JSON: {"Security":72,...}); her kategori için aynı 5 faktörlü model o kategorinin bulgularına uygulanır.</summary>
    public string? CategoryScoresJson { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public static class ScopeTypes
    {
        public const string Scan = "Scan";
    }
}
