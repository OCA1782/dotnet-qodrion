namespace Qodrion.Worker.Messaging;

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

    public const string WindowsAgentBuildRequestedQueue = "windowsagent.build.requested";
    public const string WindowsAgentBuildCompletedQueue = "windowsagent.build.completed";
}
