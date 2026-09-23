namespace Qodrion.Api.Data.Entities;

public class ScanRun
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public ScanStatus Status { get; set; } = ScanStatus.Queued;

    /// <summary>MVP'de yalnızca "Full" desteklenir (bkz. QODR-0025).</summary>
    public string Profile { get; set; } = "Full";

    public DateTime? StartedAtUtc { get; set; }
    public DateTime? FinishedAtUtc { get; set; }

    /// <summary>Serbest biçimli özet (analyzer sayısı, bulgu sayısı vb.).</summary>
    public string? ScoreSummaryJson { get; set; }

    /// <summary>
    /// QODR-0117 — bu scan'de hesaplanan dosya yolu → SHA256 içerik hash'i
    /// haritası (JSON). Bir SONRAKİ scan `IncrementalScan=true` isterse,
    /// bu değer o scan'in "önceki referans noktası" olarak kullanılır.
    /// Taranamayan (unsupported) projelerde null kalır.
    /// </summary>
    public string? FileHashesJson { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<Finding> Findings { get; set; } = new List<Finding>();
    public RiskScore? RiskScore { get; set; }
    public ICollection<Report> Reports { get; set; } = new List<Report>();
}
