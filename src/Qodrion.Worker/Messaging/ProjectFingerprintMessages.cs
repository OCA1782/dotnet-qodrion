namespace Qodrion.Worker.Messaging;

/// <summary>
/// Qodrion.Api'deki eşdeğeriyle kasıtlı olarak ayrı tutulan mesaj
/// sözleşmesi (bkz. Qodrion.Api/Messaging/ProjectFingerprintMessages.cs).
/// </summary>
public record ProjectFingerprintRequested(Guid ProjectId, string Path, string[] IgnoreRules);

public record ProjectFingerprintCompleted(Guid ProjectId, bool Supported, string? Reason, string? TechStackJson);
