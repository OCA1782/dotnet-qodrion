namespace Qodrion.Api.Data.Entities;

/// <summary>v5.2.6.2-IS_AKISI bölüm 6.3 — Scan Status Modeli.</summary>
public enum ScanStatus
{
    Queued,
    DiscoveryRunning,
    AnalyzerRunning,
    RiskScoring,
    Completed,
    PartialCompleted,
    Failed,
    Cancelled,
}
