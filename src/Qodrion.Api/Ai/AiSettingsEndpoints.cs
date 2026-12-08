using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0109 — bir tenant'ın kendi AI sağlayıcı/API key'ini
/// yapılandırması. `GateThresholdConfig`'in `RiskEndpoints`'teki
/// GET/PATCH deseniyle aynı (upsert, Admin-only yazma).
/// </summary>
public static class AiSettingsEndpoints
{
    private static readonly string[] SupportedProviders = [AiOptions.AnthropicProvider, AiOptions.OpenAiProvider];

    /// <summary>
    /// Anahtar formda yazılıysa onu kullanır; boşsa kayıtlı yapılandırmanın anahtarını çözer. Kayıtlı anahtar yalnızca
    /// KAYITLI sağlayıcı için geçerlidir: formda başka bir sağlayıcı seçiliyken anahtar girilmediyse hata döner
    /// (yanlış sağlayıcıya yanlış anahtar gönderilmesin).
    /// </summary>
    private static async Task<(string? Provider, string? ApiKey, string? Model, string? Error)> ResolveCredentialsAsync(
        string? provider, string? apiKey, string? model, Guid tenantId,
        QodrionDbContext db, IDataProtectionProvider dataProtectionProvider, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            return (provider, apiKey, model, null);
        }

        var saved = await db.TenantAiConfigs.FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
        if (saved is null)
        {
            return (provider, null, model, "Bir API key girin veya önce bir sağlayıcı kaydedin.");
        }

        if (!string.IsNullOrWhiteSpace(provider) && !string.Equals(provider, saved.Provider, StringComparison.Ordinal))
        {
            return (provider, null, model, $"Kayıtlı anahtar {saved.Provider} içindir; {provider} için API key girin.");
        }

        var savedKey = dataProtectionProvider.CreateProtector(AiProviderResolver.DataProtectionPurpose).Unprotect(saved.EncryptedApiKey);
        return (saved.Provider, savedKey, string.IsNullOrWhiteSpace(model) ? saved.Model : model, null);
    }

    public static void MapAiSettingsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/settings/ai-provider", async (QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var config = await db.TenantAiConfigs.FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

            return Results.Ok(new TenantAiConfigResponse(
                config?.Provider, config?.Model, config is not null, config?.UpdatedAtUtc));
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapPut("/api/settings/ai-provider", async (
            UpdateTenantAiConfigRequest request,
            QodrionDbContext db,
            IDataProtectionProvider dataProtectionProvider,
            IAuditLogger audit,
            ClaimsPrincipal principal,
            CancellationToken cancellationToken) =>
        {
            if (!SupportedProviders.Contains(request.Provider))
            {
                return Results.BadRequest(new { message = $"Unsupported provider: {request.Provider}. Supported: {string.Join(", ", SupportedProviders)}" });
            }

            if (string.IsNullOrWhiteSpace(request.ApiKey) || string.IsNullOrWhiteSpace(request.Model))
            {
                return Results.BadRequest(new { message = "apiKey and model are required." });
            }

            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var config = await db.TenantAiConfigs.FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
            var protector = dataProtectionProvider.CreateProtector(AiProviderResolver.DataProtectionPurpose);
            var encryptedApiKey = protector.Protect(request.ApiKey);

            if (config is null)
            {
                config = new TenantAiConfig
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    Provider = request.Provider,
                    EncryptedApiKey = encryptedApiKey,
                    Model = request.Model,
                };
                db.TenantAiConfigs.Add(config);
            }
            else
            {
                config.Provider = request.Provider;
                config.EncryptedApiKey = encryptedApiKey;
                config.Model = request.Model;
                config.UpdatedAtUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(tenantId, "TenantAiConfigUpdated", nameof(TenantAiConfig), config.Id.ToString(),
                principal.GetUserId(), metadata: new { config.Provider, config.Model });

            return Results.Ok(new TenantAiConfigResponse(config.Provider, config.Model, true, config.UpdatedAtUtc));
        }).RequireAuthorization(Policies.AdminOnly);

        // Bağlantı testi: formdaki (henüz kaydedilmemiş) değerlerle veya apiKey boşsa kayıtlı yapılandırmayla
        // sağlayıcıya çok küçük bir istek atar. Anahtar yanıta/loga yazılmaz; hata metninden de temizlenir.
        app.MapPost("/api/settings/ai-provider/test", async (
            TestTenantAiConfigRequest request,
            QodrionDbContext db,
            IDataProtectionProvider dataProtectionProvider,
            ClaimsPrincipal principal,
            CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var (provider, apiKey, model, credentialError) = await ResolveCredentialsAsync(
                request.Provider, request.ApiKey, request.Model, tenantId, db, dataProtectionProvider, cancellationToken);
            if (credentialError is not null)
            {
                return Results.Ok(new TestTenantAiConfigResponse(false, credentialError, request.Provider, request.Model, 0));
            }

            if (!SupportedProviders.Contains(provider) || string.IsNullOrWhiteSpace(model))
            {
                return Results.Ok(new TestTenantAiConfigResponse(false, "Sağlayıcı ve model zorunludur.", provider, model, 0));
            }

            var started = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                IAiProvider client = provider == AiOptions.AnthropicProvider
                    ? new AnthropicAiProvider(apiKey, model)
                    : new OpenAiAiProvider(apiKey, model);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                await client.CompleteAsync("Yalnızca OK yaz.", timeout.Token);

                return Results.Ok(new TestTenantAiConfigResponse(true, "Bağlantı başarılı; sağlayıcı yanıt verdi.", provider, model, started.ElapsedMilliseconds));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Results.Ok(new TestTenantAiConfigResponse(false, "Sağlayıcı 30 saniyede yanıt vermedi.", provider, model, started.ElapsedMilliseconds));
            }
            catch (Exception ex)
            {
                var message = ex.Message.Replace(apiKey, "***", StringComparison.Ordinal);
                if (message.Length > 400)
                {
                    message = message[..400] + "…";
                }

                return Results.Ok(new TestTenantAiConfigResponse(false, $"Bağlantı kurulamadı: {message}", provider, model, started.ElapsedMilliseconds));
            }
        }).RequireAuthorization(Policies.AdminOnly);

        // "Hesabınızdaki modeller": anahtarla sağlayıcıdan model listesini çeker; sohbet modellerini süzüp her birine
        // genel bir fiyat/performans sınıfı ve yorum ekler (bkz. AiModelAdvisor). Anahtar yanıta yazılmaz.
        app.MapPost("/api/settings/ai-provider/models", async (
            ListAiModelsRequest request,
            QodrionDbContext db,
            IDataProtectionProvider dataProtectionProvider,
            IAiModelCatalog catalog,
            ClaimsPrincipal principal,
            CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var (provider, apiKey, _, credentialError) = await ResolveCredentialsAsync(
                request.Provider, request.ApiKey, null, tenantId, db, dataProtectionProvider, cancellationToken);
            if (credentialError is not null)
            {
                return Results.Ok(new ListAiModelsResponse(false, credentialError, []));
            }

            if (!SupportedProviders.Contains(provider))
            {
                return Results.Ok(new ListAiModelsResponse(false, "Desteklenmeyen sağlayıcı.", []));
            }

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var raw = await catalog.ListAsync(provider!, apiKey!, timeout.Token);
                var options = AiModelAdvisor.Advise(provider!, raw);

                return Results.Ok(new ListAiModelsResponse(
                    true,
                    options.Count == 0 ? "Hesabınızda uygun bir sohbet modeli bulunamadı." : $"{options.Count} model listelendi.",
                    options.Select(o => new AiModelOptionResponse(o.Id, o.DisplayName, o.Tier, o.TierLabel, o.Comment, o.Recommended)).ToList()));
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Results.Ok(new ListAiModelsResponse(false, "Sağlayıcı 30 saniyede yanıt vermedi.", []));
            }
            catch (Exception ex)
            {
                var message = ex.Message.Replace(apiKey!, "***", StringComparison.Ordinal);
                if (message.Length > 400)
                {
                    message = message[..400] + "…";
                }

                return Results.Ok(new ListAiModelsResponse(false, $"Model listesi alınamadı: {message}", []));
            }
        }).RequireAuthorization(Policies.AdminOnly);

        app.MapDelete("/api/settings/ai-provider", async (
            QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var config = await db.TenantAiConfigs.FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
            if (config is null)
            {
                return Results.NoContent();
            }

            db.TenantAiConfigs.Remove(config);
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(tenantId, "TenantAiConfigRemoved", nameof(TenantAiConfig), config.Id.ToString(), principal.GetUserId());

            return Results.NoContent();
        }).RequireAuthorization(Policies.AdminOnly);
    }
}
