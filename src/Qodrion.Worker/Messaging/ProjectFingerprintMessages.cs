namespace Qodrion.Worker.Messaging;

/// <summary>
/// Qodrion.Api'deki eşdeğeriyle kasıtlı olarak ayrı tutulan mesaj
/// sözleşmesi (bkz. Qodrion.Api/Messaging/ProjectFingerprintMessages.cs).
/// </summary>
/// <summary>QODR-0151 — `GitUrl`/`GitRef`, `ScanRequested`'deki eşdeğeriyle aynı anlama gelir (bkz. o dosyadaki doc yorumu).</summary>
public record ProjectFingerprintRequested(Guid ProjectId, string Path, string[] IgnoreRules, string? GitUrl = null, string? GitRef = null);

public record ProjectFingerprintCompleted(Guid ProjectId, bool Supported, string? Reason, string? TechStackJson);
