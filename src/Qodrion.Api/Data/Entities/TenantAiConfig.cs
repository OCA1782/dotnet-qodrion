namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0109 — bir tenant'ın kendi AI sağlayıcı/API key tercihi.
/// Tenant başına tek kayıt (bkz. `GateThresholdConfig` ile aynı desen).
/// Hiç yapılandırılmamış bir tenant için sistem, `Ai:Provider`
/// appsettings/env'inden gelen global varsayılan sağlayıcıya düşer
/// (bkz. `IAiProviderResolver`). `EncryptedApiKey`, ASP.NET Core'un
/// `IDataProtector`'ıyla şifrelenir — düz metin hiçbir zaman DB'ye
/// yazılmaz veya API yanıtında geri dönmez.
/// </summary>
public class TenantAiConfig
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string Provider { get; set; }
    public required string EncryptedApiKey { get; set; }
    public required string Model { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
