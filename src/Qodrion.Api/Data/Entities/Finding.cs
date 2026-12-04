namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 Canonical Finding Schema'nın DB'ye kalıcı hâli. Worker'ın
/// in-memory `Qodrion.Worker.Analyzers.Finding` record'undan (QODR-0012)
/// bilinçli olarak ayrı tutulur — ikisi arasındaki köprü, mesaj gövdesi
/// (JSON) üzerinden QODR-0025'te kurulur.
/// </summary>
public class Finding
{
    public Guid Id { get; set; }
    public Guid ScanRunId { get; set; }
    public ScanRun? ScanRun { get; set; }

    public required string RuleId { get; set; }
    public required string Title { get; set; }
    public FindingCategory Category { get; set; }
    public FindingSeverity Severity { get; set; }
    public FindingConfidence Confidence { get; set; }

    public required string FilePath { get; set; }
    public int? LineStart { get; set; }
    public int? LineEnd { get; set; }

    public required string EvidenceType { get; set; }
    public string? EvidenceHash { get; set; }

    public required string AnalyzerName { get; set; }
    public required string AnalyzerVersion { get; set; }
    public string? RemediationHint { get; set; }

    public FindingLifecycleStatus LifecycleStatus { get; set; } = FindingLifecycleStatus.Open;

    /// <summary>QODR-0106 — triage sahibi. Düz scalar kolon, `RemediationPlan.ApprovedByUserId` ile aynı desen.</summary>
    public Guid? AssignedToUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>QODR-0171 — kanıt ayrı tabloda (v6.1 FindingEvidence); <see cref="EvidenceType"/>/<see cref="EvidenceHash"/> geriye dönük uyumluluk için burada da kalır.</summary>
    public ICollection<FindingEvidence> Evidence { get; set; } = new List<FindingEvidence>();
}
