using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0109 — `TenantAiConfig.EncryptedApiKey`'i şifreleyip/çözmek için
/// kullanılan sabit bir "amaç" (purpose) string'i. `IDataProtector`'ın
/// tasarımı: aynı amaçla oluşturulan bir protector, farklı süreç/host'lar
/// arasında (aynı key ring'i paylaştıkları sürece) şifresini çözebilir.
/// </summary>
public class AiProviderResolver(QodrionDbContext db, IAiProvider defaultProvider, IDataProtectionProvider dataProtectionProvider)
    : IAiProviderResolver
{
    public const string DataProtectionPurpose = "Qodrion.TenantAiConfig.ApiKey";

    public async Task<IAiProvider> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        var config = await db.TenantAiConfigs.FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        if (config is null)
        {
            return defaultProvider;
        }

        var protector = dataProtectionProvider.CreateProtector(DataProtectionPurpose);
        var apiKey = protector.Unprotect(config.EncryptedApiKey);

        return config.Provider switch
        {
            AiOptions.AnthropicProvider => new AnthropicAiProvider(apiKey, config.Model),
            AiOptions.OpenAiProvider => new OpenAiAiProvider(apiKey, config.Model),
            _ => defaultProvider,
        };
    }
}
