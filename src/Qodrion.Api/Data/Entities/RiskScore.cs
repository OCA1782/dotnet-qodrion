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

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
