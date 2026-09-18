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
        app.MapGet("/api/scans/{scanId:guid}/risk-score", async (Guid scanId, QodrionDbContext db) =>
        {
            var riskScore = await db.RiskScores.FirstOrDefaultAsync(r => r.ScanRunId == scanId);
            if (riskScore is null)
            {
                return Results.NotFound();
            }

            var factors = riskScore.FactorsJson is not null
                ? JsonSerializer.Deserialize<RiskFactorBreakdown>(riskScore.FactorsJson)
                : null;

            var legacyIndex = factors?.LegacyObsolescenceIndex ?? 0;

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
                riskScore.CreatedAtUtc));
        }).RequireAuthorization();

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
