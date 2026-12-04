using Qodrion.Api.Messaging;

namespace Qodrion.Api.Config;

/// <summary>
/// QODR-0162 — açılışta yapılandırmayı DOĞRULAR (fail-fast). Eskiden yanlış/eksik ayar (ör. geçersiz CORS
/// origin'i, production'da kalıcı olmayan DataProtection) servis "başarıyla" ayağa kalktıktan sonra, çok
/// sonra ve anlaşılması zor biçimde ortaya çıkıyordu. Tüm hatalar TEK istisnada toplanır.
/// </summary>
public static class StartupConfigValidator
{
    public static IReadOnlyList<string> Validate(IConfiguration configuration, bool isDevelopment)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Postgres")))
        {
            errors.Add("ConnectionStrings:Postgres boş olamaz.");
        }

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Length == 0)
        {
            errors.Add("Cors:AllowedOrigins en az bir origin içermelidir (tarayıcı arayüzü API'ye erişemez).");
        }

        foreach (var origin in origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query))
            {
                errors.Add($"Cors:AllowedOrigins içindeki '{origin}' geçerli bir origin değil (örn. http://localhost:3000; yol/sorgu içermemeli).");
            }
        }

        if (string.IsNullOrWhiteSpace(configuration["RabbitMq:Host"]))
        {
            errors.Add("RabbitMq:Host boş olamaz.");
        }

        if (!int.TryParse(configuration["RabbitMq:Port"] ?? "5672", out var port) || port is < 1 or > 65535)
        {
            errors.Add("RabbitMq:Port 1-65535 aralığında olmalıdır.");
        }

        // DataProtection anahtarları kalıcı değilse konteyner yeniden başlayınca şifreli Git PAT / AI anahtarları ve
        // outbox payload'ları çözülemez. Development dışında zorunlu.
        if (!isDevelopment && string.IsNullOrWhiteSpace(configuration["DataProtection:KeysPath"]))
        {
            errors.Add("DataProtection:KeysPath, Development dışında zorunludur (anahtarlar kalıcı bir volume'da tutulmalı).");
        }

        var certPath = configuration["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(certPath))
        {
            if (!File.Exists(certPath))
            {
                errors.Add($"DataProtection:CertificatePath dosyası bulunamadı: '{certPath}'.");
            }

            foreach (var previous in configuration.GetSection("DataProtection:PreviousCertificatePaths").Get<string[]>() ?? [])
            {
                if (!File.Exists(previous))
                {
                    errors.Add($"DataProtection:PreviousCertificatePaths içindeki dosya bulunamadı: '{previous}'.");
                }
            }
        }

        PositiveInt(configuration, $"{OutboxOptions.SectionName}:PollSeconds", errors);
        PositiveInt(configuration, $"{OutboxOptions.SectionName}:BatchSize", errors);
        PositiveInt(configuration, $"{OutboxOptions.SectionName}:MaxAttempts", errors);
        PositiveInt(configuration, $"{OutboxOptions.SectionName}:LeaseSeconds", errors);
        PositiveInt(configuration, $"{ReconcilerOptions.SectionName}:StuckAfterMinutes", errors);
        PositiveInt(configuration, $"{ReconcilerOptions.SectionName}:CheckEveryMinutes", errors);
        PositiveInt(configuration, "Governance:SuppressionMaxDays", errors);
        PositiveInt(configuration, "Governance:SuppressionExpiringNoticeDays", errors);
        foreach (var key in new[] { "ReportDays", "PatchRunDays", "PromptRunDays", "RawAnalyzerOutputDays", "ScanArtifactDays", "SuppressionDaysAfterExpiry" })
        {
            PositiveInt(configuration, $"Retention:{key}", errors);
        }

        return errors;
    }

    public static void ValidateOrThrow(IConfiguration configuration, bool isDevelopment)
    {
        var errors = Validate(configuration, isDevelopment);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Qodrion yapılandırması geçersiz:" + Environment.NewLine + " - " + string.Join(Environment.NewLine + " - ", errors));
        }
    }

    private static void PositiveInt(IConfiguration configuration, string key, List<string> errors)
    {
        var raw = configuration[key];
        if (raw is not null && (!int.TryParse(raw, out var value) || value < 1))
        {
            errors.Add($"{key} pozitif bir tam sayı olmalıdır (verilen: '{raw}').");
        }
    }
}
