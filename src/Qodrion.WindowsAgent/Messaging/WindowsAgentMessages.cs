namespace Qodrion.WindowsAgent.Messaging;

/// <summary>
/// `Qodrion.Worker`'daki eşdeğeriyle kasıtlı olarak ayrı tutulan mesaj
/// sözleşmesi (bkz. `Qodrion.Worker/Messaging/WindowsAgentMessages.cs`).
/// `ProjectPath`, gerçek yerel proje köküdür — Agent zaten aynı
/// makinede/ağda çalıştığından mesaj içeriğinde yalnızca bu path taşınır,
/// gerçek dosya içeriği (kaynak kod) hiçbir zaman payload'a yazılmaz
/// (QODR-0007 ilkesiyle tutarlı).
/// </summary>
public record WindowsAgentBuildRequested(Guid ScanRunId, string ProjectPath);

/// <summary>
/// `Status`: "Succeeded" veya "Failed". `DiagnosticsSummary`, derleyici
/// tanılama mesajlarının (dosya:satır + hata kodu + mesaj) kısa bir
/// özetidir — asla ham kaynak kod satırı içermez.
/// </summary>
public record WindowsAgentBuildCompleted(Guid ScanRunId, string Status, int ErrorCount, string? DiagnosticsSummary);

/// <summary>
/// QODR-0069 — Agent, Api'ye doğrudan HTTP ile konuşmaz (yalnızca
/// RabbitMQ üzerinden). Api'nin Agent'ın bağlı/görülebilir olup
/// olmadığını bilmesi için periyodik olarak yayınlanan tek yönlü bir
/// sinyal; bir ".completed" karşılığı yoktur.
/// </summary>
public record WindowsAgentHeartbeat(DateTime SentAtUtc);
