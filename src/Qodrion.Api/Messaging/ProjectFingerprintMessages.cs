namespace Qodrion.Api.Messaging;

/// <summary>
/// Bilerek Qodrion.Worker'daki eşdeğeriyle ayrı tutulan, küçük ve durağan bir
/// mesaj sözleşmesi (JSON üzerinden haberleşir; iki proje birbirine
/// referans vermez). Büyürse ortak bir "Qodrion.Contracts" paketine
/// taşınması değerlendirilebilir.
/// </summary>
/// <summary>QODR-0151 — `GitUrl`/`GitRef`, `ScanRequested`'deki eşdeğeriyle aynı anlama gelir (bkz. o dosyadaki doc yorumu).</summary>
public record ProjectFingerprintRequested(Guid ProjectId, string Path, string[] IgnoreRules, string? GitUrl = null, string? GitRef = null);

public record ProjectFingerprintCompleted(Guid ProjectId, bool Supported, string? Reason, string? TechStackJson);
