namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0109 — bir tenant'ın `TenantAiConfig`'i varsa (kendi Anthropic/
/// OpenAI key'ini girdiyse) onu, yoksa DI'da kayıtlı global varsayılan
/// `IAiProvider`'ı (appsettings/env'den, bkz. `Program.cs`) döner.
/// `AiEndpoints`/`ReportGenerationWorker`'ın `IAiProvider`'ı DOĞRUDAN
/// enjekte etmesi yerine kullanılır.
/// </summary>
public interface IAiProviderResolver
{
    Task<IAiProvider> ResolveAsync(Guid tenantId, CancellationToken cancellationToken = default);
}
