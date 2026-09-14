namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 13 — bir ScanRun için üretilen bir raporun (DOCX/PDF/
/// Markdown) meta verisi. Gerçek dosya içeriği diskte tutulur
/// (`FilePath`); bu satır yalnızca üretim durumunu ve konumunu izler.
/// Retention: 180 gün (bkz. QODR-0035 temizleme job'u).
/// </summary>
public class Report
{
    public Guid Id { get; set; }
    public Guid ScanRunId { get; set; }
    public ScanRun? ScanRun { get; set; }

    public ReportFormat Format { get; set; }
    public ReportStatus Status { get; set; } = ReportStatus.Queued;

    public string? FilePath { get; set; }
    public DateTime? GeneratedAtUtc { get; set; }

    /// <summary>Rapor içerik/şema sürümü — ileride şablon değişince eski raporları ayırt etmek için.</summary>
    public string TemplateVersion { get; set; } = "1.0";

    /// <summary>Üretim başarısız olduğunda hata mesajı (retry akışında görüntülenir).</summary>
    public string? FailureReason { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
