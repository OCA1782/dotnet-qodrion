using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Risk;

public static class RiskEndpoints
{
    public static void MapRiskEndpoints(this WebApplication app)
    {
        // QODR-0122 — daha önce tenant kontrolü yoktu (yalnızca
        // authenticated olmak yetiyordu): herhangi bir tenant'ın
        // kullanıcısı, scanId'sini bilirse/tahmin ederse başka bir
        // tenant'ın risk skorunu görebiliyordu. QODR-0096/0097 ile aynı
        // desen: 404 (403 değil, var olup olmadığını sızdırmamak için).
        app.MapGet("/api/scans/{scanId:guid}/risk-score", async (Guid scanId, QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            var riskScore = await db.RiskScores.FirstOrDefaultAsync(r => r.ScanRunId == scanId, cancellationToken);
            if (riskScore is null)
            {
                return Results.NotFound();
            }

            var factors = riskScore.FactorsJson is not null
                ? JsonSerializer.Deserialize<RiskFactorBreakdown>(riskScore.FactorsJson)
                : null;

            var legacyIndex = factors?.LegacyObsolescenceIndex ?? 0;

            var activeOverride = await db.GateOverrides
                .Where(g => g.ScanRunId == scanId && g.ExpiresAtUtc > DateTime.UtcNow)
                .OrderByDescending(g => g.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);

            return Results.Ok(new RiskScoreResponse(
                riskScore.ScanRunId,
                riskScore.OverallScore,
                riskScore.GateResult.ToString(),
                factors?.SeverityFactor ?? 0,
                factors?.BusinessCriticalityFactor ?? 0,
                factors?.BlastRadiusFactor ?? 0,
                factors?.TestCoverageRiskFactor ?? 0,
                factors?.ConfidenceFactor ?? 0,
                legacyIndex,
                LegacyObsolescenceIndexCalculator.Categorize(legacyIndex),
                riskScore.CreatedAtUtc,
                activeOverride is not null,
                activeOverride?.ExpiresAtUtc,
                activeOverride?.Reason,
                riskScore.ScopeType,
                riskScore.ThresholdsJson,
                riskScore.GatesJson is null ? null : JsonSerializer.Deserialize<List<GateDecision>>(riskScore.GatesJson),
                riskScore.CategoryScoresJson is null ? null : JsonSerializer.Deserialize<Dictionary<string, int>>(riskScore.CategoryScoresJson),
                factors?.BlastRadiusSource ?? RiskSignalSources.FileProxy,
                factors?.TestCoverageSource ?? RiskSignalSources.RuleProxy));
        }).RequireAuthorization();

        // QODR-0122 — v6.1 §4/§9/§15 "Break-Glass": yalnızca Approver rolü (v6.1 §4),
        // gerekçe + süre sınırlı olarak bir Block gate kararını aşabilir.
        // `GateResult` bu sistemde hiçbir eylemi programatik olarak
        // engellemediğinden (yalnızca rapor/dashboard'da gösteriliyor),
        // "override" burada bilinçli/denetlenebilir bir istisna kaydıdır
        // — zorunlu `SecurityGateBypassed` audit event'iyle birlikte.
        app.MapPost("/api/scans/{scanId:guid}/gate-override", async (
            Guid scanId, GateOverrideRequest request, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return Results.BadRequest(new { message = "Reason is required to override a gate." });
            }

            if (request.ValidHours is < 1 or > 72)
            {
                return Results.BadRequest(new { message = "ValidHours must be between 1 and 72." });
            }

            var riskScore = await db.RiskScores.FirstOrDefaultAsync(r => r.ScanRunId == scanId, cancellationToken);
            if (riskScore is null)
            {
                return Results.NotFound();
            }

            if (riskScore.GateResult != GateResult.Block)
            {
                return Results.Conflict(new { message = $"Gate is not Blocked (current result: {riskScore.GateResult}); nothing to override." });
            }

            var hasActiveOverride = await db.GateOverrides
                .AnyAsync(g => g.ScanRunId == scanId && g.ExpiresAtUtc > DateTime.UtcNow, cancellationToken);
            if (hasActiveOverride)
            {
                return Results.Conflict(new { message = "An active override already exists for this scan." });
            }

            var actorId = principal.GetUserId();
            if (actorId is null)
            {
                return Results.Unauthorized();
            }

            var gateOverride = new GateOverride
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanId,
                TenantId = tenantId,
                ApproverUserId = actorId.Value,
                Reason = request.Reason,
                ExpiresAtUtc = DateTime.UtcNow.AddHours(request.ValidHours),
            };

            db.GateOverrides.Add(gateOverride);
            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(tenantId, "SecurityGateBypassed", nameof(GateOverride), gateOverride.Id.ToString(), actorId,
                metadata: new { ScanRunId = scanId, request.Reason, gateOverride.ExpiresAtUtc });

            return Results.Created($"/api/scans/{scanId}/risk-score", new GateOverrideResponse(
                gateOverride.Id, gateOverride.ScanRunId, gateOverride.ApproverUserId, gateOverride.Reason,
                gateOverride.ExpiresAtUtc, gateOverride.CreatedAtUtc));
        }).RequireAuthorization(Policies.ApproverOnly);

        app.MapGet("/api/risk/gate-thresholds", async (QodrionDbContext db, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var config = await db.GateThresholdConfigs
                .FirstOrDefaultAsync(g => g.TenantId == tenantId, cancellationToken);

            return Results.Ok(new GateThresholdResponse(
                config?.WarnThreshold ?? GateEvaluator.DefaultWarnThreshold,
                config?.BlockThreshold ?? GateEvaluator.DefaultBlockThreshold,
                config?.UpdatedAtUtc,
                config?.UpdatedByUserId));
        }).RequireAuthorization();

        app.MapPatch("/api/risk/gate-thresholds", async (
            UpdateGateThresholdRequest request,
            QodrionDbContext db,
            IAuditLogger audit,
            ClaimsPrincipal principal,
            CancellationToken cancellationToken) =>
        {
            if (request.WarnThreshold is < 0 or > 100 || request.BlockThreshold is < 0 or > 100)
            {
                return Results.BadRequest(new { message = "warnThreshold and blockThreshold must be between 0 and 100." });
            }

            if (request.WarnThreshold >= request.BlockThreshold)
            {
                return Results.BadRequest(new { message = "warnThreshold must be less than blockThreshold." });
            }

            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var config = await db.GateThresholdConfigs
                .FirstOrDefaultAsync(g => g.TenantId == tenantId, cancellationToken);

            if (config is null)
            {
                config = new GateThresholdConfig { Id = Guid.NewGuid(), TenantId = tenantId };
                db.GateThresholdConfigs.Add(config);
            }

            var actorId = principal.GetUserId();
            config.WarnThreshold = request.WarnThreshold;
            config.BlockThreshold = request.BlockThreshold;
            config.UpdatedAtUtc = DateTime.UtcNow;
            config.UpdatedByUserId = actorId;

            await db.SaveChangesAsync(cancellationToken);

            await audit.LogAsync(tenantId, "GateThresholdsUpdated", nameof(GateThresholdConfig), config.Id.ToString(), actorId,
                metadata: new { config.WarnThreshold, config.BlockThreshold });

            return Results.Ok(new GateThresholdResponse(config.WarnThreshold, config.BlockThreshold, config.UpdatedAtUtc, config.UpdatedByUserId));
        }).RequireAuthorization(Policies.AdminOnly);
    }
}
