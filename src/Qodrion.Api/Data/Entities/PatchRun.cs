namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 11/13 — bir dry-run denemesinin sonucu. `DiffRef`,
/// `Report.FilePath` deseniyle tutarlı olarak yerel diske yazılan diff
/// dosyasının yoludur (ham diff metni DB'ye inline yazılmaz). Retention:
/// 180 gün (bkz. QODR-0052).
/// </summary>
public class PatchRun
{
    public Guid Id { get; set; }
    public Guid RemediationPlanId { get; set; }
    public RemediationPlan? RemediationPlan { get; set; }

    public PatchRunStatus Status { get; set; } = PatchRunStatus.Queued;
    public string? DiffRef { get; set; }
    public string? ValidationDiagnostics { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
}
