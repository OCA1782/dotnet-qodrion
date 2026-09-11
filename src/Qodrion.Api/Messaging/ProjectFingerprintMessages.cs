namespace Qodrion.Api.Messaging;

/// <summary>
/// Bilerek Qodrion.Worker'daki eşdeğeriyle ayrı tutulan, küçük ve durağan bir
/// mesaj sözleşmesi (JSON üzerinden haberleşir; iki proje birbirine
/// referans vermez). Büyürse ortak bir "Qodrion.Contracts" paketine
/// taşınması değerlendirilebilir.
/// </summary>
public record ProjectFingerprintRequested(Guid ProjectId, string Path, string[] IgnoreRules);

public record ProjectFingerprintCompleted(Guid ProjectId, bool Supported, string? Reason, string? TechStackJson);
