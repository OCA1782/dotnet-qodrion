namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0119 — v6.1 §13 "Raw analyzer output: 30 gün, debug ve
/// doğrulama için". Worker'ın `ScanCompleted` mesajında gönderdiği TÜM
/// bulguları (Policy Lite disabled-rule filtresinden VE `Finding` olarak
/// persist edilmeden önce), tam olarak alındığı haliyle tutar — bir
/// kural devre dışı bırakıldığında bulgunun hiç tespit edilmediği mi
/// yoksa tespit edilip filtrelendiği mi ayırt edilebilsin diye.
/// Gitleaks zaten secret DEĞERİNİ hiçbir zaman `Finding`'e yazmıyor
/// (yalnızca `EvidenceHash`) — bu yüzden burada tutulan veri de zaten
/// redakte edilmiş durumda.
/// </summary>
public class RawAnalyzerOutput
{
    public Guid Id { get; set; }
    public Guid ScanRunId { get; set; }
    public ScanRun? ScanRun { get; set; }

    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string RawFindingsJson { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
