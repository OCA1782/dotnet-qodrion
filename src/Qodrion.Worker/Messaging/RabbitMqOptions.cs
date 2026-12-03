namespace Qodrion.Worker.Messaging;

public class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    /// <summary>
    /// QODR-0164 — kuyruk adlarına eklenen opsiyonel önek (ortam değişkeni <c>QODRION_QUEUE_PREFIX</c>).
    /// Üretimde boştur; testler her süreç için benzersiz bir önek verir, böylece paylaşılan kuyruklar yüzünden
    /// birbirine karışmadan (ve aynı anda) koşabilir. DİKKAT: kuyruk alanları bu önekten SONRA tanımlanmalıdır.
    /// </summary>
    public static readonly string QueuePrefix = Environment.GetEnvironmentVariable("QODRION_QUEUE_PREFIX") ?? string.Empty;


    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";

    public static readonly string ProjectFingerprintQueue = QueuePrefix + "project.fingerprint";
    public static readonly string ProjectFingerprintCompletedQueue = QueuePrefix + "project.fingerprint.completed";

    public static readonly string ScanRequestedQueue = QueuePrefix + "project.scan.requested";
    public static readonly string ScanCompletedQueue = QueuePrefix + "project.scan.completed";

    public static readonly string RemediationDryRunRequestedQueue = QueuePrefix + "remediation.dryrun.requested";
    public static readonly string RemediationDryRunCompletedQueue = QueuePrefix + "remediation.dryrun.completed";

    public static readonly string WindowsAgentBuildRequestedQueue = QueuePrefix + "windowsagent.build.requested";
    public static readonly string WindowsAgentBuildCompletedQueue = QueuePrefix + "windowsagent.build.completed";
}
