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

    /// <summary>
    /// QODR-0164 — kuyruk adlarına eklenen opsiyonel önek (ortam değişkeni <c>QODRION_QUEUE_PREFIX</c>).
    /// Üretimde boştur; testler her süreç için benzersiz bir önek verir, böylece paylaşılan kuyruklar yüzünden
    /// birbirine karışmadan (ve aynı anda) koşabilir. DİKKAT: kuyruk alanları bu önekten SONRA tanımlanmalıdır.
    /// </summary>
    public static readonly string QueuePrefix = Environment.GetEnvironmentVariable("QODRION_QUEUE_PREFIX") ?? string.Empty;


    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5773;
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";

    public static readonly string WindowsAgentBuildRequestedQueue = QueuePrefix + "windowsagent.build.requested";
    public static readonly string WindowsAgentBuildCompletedQueue = QueuePrefix + "windowsagent.build.completed";

    /// <summary>QODR-0069 — Api'nin Agent'ın "bağlı" olduğunu bilmesi için periyodik heartbeat.</summary>
    public static readonly string WindowsAgentHeartbeatQueue = QueuePrefix + "windowsagent.heartbeat";
}
