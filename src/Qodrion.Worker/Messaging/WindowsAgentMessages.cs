namespace Qodrion.Worker.Messaging;

/// <summary>
/// `Qodrion.WindowsAgent`'taki eşdeğeriyle kasıtlı olarak ayrı tutulan
/// mesaj sözleşmesi (bkz. `Qodrion.WindowsAgent/Messaging/
/// WindowsAgentMessages.cs`). `ProjectPath`, gerçek yerel proje
/// köküdür — kaynak kod içeriği hiçbir zaman payload'a yazılmaz.
/// </summary>
public record WindowsAgentBuildRequested(Guid ScanRunId, string ProjectPath);

/// <summary>`Status`: "Succeeded" veya "Failed".</summary>
public record WindowsAgentBuildCompleted(Guid ScanRunId, string Status, int ErrorCount, string? DiagnosticsSummary);
