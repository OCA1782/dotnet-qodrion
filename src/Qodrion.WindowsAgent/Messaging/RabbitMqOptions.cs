namespace Qodrion.WindowsAgent.Messaging;

/// <summary>
/// `Qodrion.Worker`/`Qodrion.Api`'deki eşdeğerinden kasıtlı ayrı tutulan
/// bağımsız bir kopya (proje ayrımı ilkesi, bkz. QODR-0008/0012). Agent,
/// müşterinin kendi Windows makinesinde native çalışır (konteyner değil)
/// — bu yüzden varsayılan `Port`, host-side erişim için kullanılan
/// `Qodrion.Api`/appsettings.json'daki ile aynı (5773), konteyner-içi
/// sabit değer olan 5672 değil.
/// </summary>
public class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5773;
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";

    public const string WindowsAgentBuildRequestedQueue = "windowsagent.build.requested";
    public const string WindowsAgentBuildCompletedQueue = "windowsagent.build.completed";

    /// <summary>QODR-0069 — Api'nin Agent'ın "bağlı" olduğunu bilmesi için periyodik heartbeat.</summary>
    public const string WindowsAgentHeartbeatQueue = "windowsagent.heartbeat";
}
