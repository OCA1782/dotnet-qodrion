namespace Qodrion.Api.Messaging;

public class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";

    public const string ProjectFingerprintQueue = "project.fingerprint";
    public const string ProjectFingerprintCompletedQueue = "project.fingerprint.completed";

    public const string ScanRequestedQueue = "project.scan.requested";
    public const string ScanCompletedQueue = "project.scan.completed";

    public const string RemediationDryRunRequestedQueue = "remediation.dryrun.requested";
    public const string RemediationDryRunCompletedQueue = "remediation.dryrun.completed";

    /// <summary>QODR-0069 — Windows Agent'tan gelen periyodik heartbeat sinyali.</summary>
    public const string WindowsAgentHeartbeatQueue = "windowsagent.heartbeat";
}
