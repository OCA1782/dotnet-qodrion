namespace Qodrion.Api.Scans;

/// <summary>
/// Gerçek proje yolu DB'ye hiç yazılmaz (QODR-0007 ilkesi); bu nedenle her
/// scan talebinde tekrar taşınır. MVP'de yalnızca "Full Scan" desteklenir.
/// </summary>
public record StartScanRequest(string Path);

public record ScanRunResponse(
    Guid Id,
    Guid ProjectId,
    string Status,
    string Profile,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    string? ScoreSummaryJson,
    DateTime CreatedAtUtc);
