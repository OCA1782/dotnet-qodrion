namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0071 — hangi <see cref="Ai.IAiProvider"/> implementasyonunun
/// DI'da kayıtlı olacağını (<see cref="Provider"/>) ve Anthropic
/// sağlayıcısının kimlik bilgilerini/modelini belirler.
/// <see cref="AnthropicApiKey"/> hiçbir committed appsettings
/// dosyasına yazılmaz — yalnızca ortam değişkeni/user-secrets
/// üzerinden sağlanır (`Jwt:Secret` için izlenen desenle tutarlı).
/// Varsayılan <see cref="Provider"/> değeri <see cref="StubProvider"/>'dır
/// — bir API anahtarı olmadan da uygulama çalışmaya devam eder.
/// </summary>
public class AiOptions
{
    public const string SectionName = "Ai";

    public const string StubProvider = "Stub";
    public const string AnthropicProvider = "Anthropic";
    public const string OpenAiProvider = "OpenAI";

    public string Provider { get; set; } = StubProvider;
    public string? AnthropicApiKey { get; set; }

    /// <summary>
    /// Bilinçli olarak sabit bir varsayılanı yok — hangi Claude
    /// modelinin kullanılacağı yalnızca kullanıcının hesabına/planına
    /// bağlı, bu yüzden `Provider: "Anthropic"` seçildiğinde açıkça
    /// config'te belirtilmesi zorunludur.
    /// </summary>
    public string? AnthropicModel { get; set; }

    /// <summary>QODR-0109 — global varsayılan sağlayıcı olarak OpenAI de seçilebilir (`Provider: "OpenAI"`).</summary>
    public string? OpenAiApiKey { get; set; }
    public string? OpenAiModel { get; set; }

    public int TimeoutSeconds { get; set; } = 30;
}
