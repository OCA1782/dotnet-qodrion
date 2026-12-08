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

            var provider = request.Provider;
            var model = request.Model;
            var apiKey = request.ApiKey;

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                var saved = await db.TenantAiConfigs.FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);
                if (saved is null)
                {
                    return Results.Ok(new TestTenantAiConfigResponse(false, "Test için bir API key girin veya önce bir sağlayıcı kaydedin.", null, null, 0));
                }

                apiKey = dataProtectionProvider.CreateProtector(AiProviderResolver.DataProtectionPurpose).Unprotect(saved.EncryptedApiKey);
                provider = string.IsNullOrWhiteSpace(provider) ? saved.Provider : provider;
                model = string.IsNullOrWhiteSpace(model) ? saved.Model : model;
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
