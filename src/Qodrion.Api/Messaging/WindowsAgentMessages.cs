namespace Qodrion.Api.Messaging;

/// <summary>
/// `Qodrion.WindowsAgent`'taki eşdeğeriyle kasıtlı olarak ayrı tutulan
/// mesaj sözleşmesi (bkz. `Qodrion.WindowsAgent/Messaging/
/// WindowsAgentMessages.cs`, QODR-0008/0012 proje ayrımı ilkesi).
/// </summary>
public record WindowsAgentHeartbeat(DateTime SentAtUtc);
