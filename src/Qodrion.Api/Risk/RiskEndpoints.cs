using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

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
    }
}
