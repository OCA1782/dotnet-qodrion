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
