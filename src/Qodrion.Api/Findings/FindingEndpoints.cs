using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Findings;

public static class FindingEndpoints
{
    public static void MapFindingEndpoints(this WebApplication app)
    {
        app.MapGet("/api/scans/{scanId:guid}/findings", async (
            Guid scanId,
            QodrionDbContext db,
            string? severity,
            string? category,
            string? status,
            int skip = 0,
            int take = 50) =>
        {
            var scanExists = await db.ScanRuns.AnyAsync(s => s.Id == scanId);
            if (!scanExists)
            {
                return Results.NotFound();
            }

            var query = db.Findings.Where(f => f.ScanRunId == scanId);

            if (!string.IsNullOrWhiteSpace(severity))
            {
                if (!Enum.TryParse<FindingSeverity>(severity, ignoreCase: true, out var severityValue))
                {
                    return Results.BadRequest(new { message = $"Invalid severity: {severity}" });
                }
                query = query.Where(f => f.Severity == severityValue);
            }

            if (!string.IsNullOrWhiteSpace(category))
            {
                if (!Enum.TryParse<FindingCategory>(category, ignoreCase: true, out var categoryValue))
                {
                    return Results.BadRequest(new { message = $"Invalid category: {category}" });
                }
                query = query.Where(f => f.Category == categoryValue);
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<FindingLifecycleStatus>(status, ignoreCase: true, out var statusValue))
                {
                    return Results.BadRequest(new { message = $"Invalid status: {status}" });
                }
                query = query.Where(f => f.LifecycleStatus == statusValue);
            }

            var findings = await query
                .OrderByDescending(f => f.CreatedAtUtc)
                .Skip(Math.Max(skip, 0))
                .Take(Math.Clamp(take, 1, 200))
                .ToListAsync();

            return Results.Ok(findings.Select(ToResponse));
        }).RequireAuthorization();

        app.MapGet("/api/findings/{findingId:guid}", async (Guid findingId, QodrionDbContext db) =>
        {
            var finding = await db.Findings.FindAsync(findingId);
            return finding is null ? Results.NotFound() : Results.Ok(ToResponse(finding));
        }).RequireAuthorization();
    }

    private static FindingResponse ToResponse(Finding f) => new(
        f.Id,
        f.ScanRunId,
        f.RuleId,
        f.Title,
        f.Category.ToString(),
        f.Severity.ToString(),
        f.Confidence.ToString(),
        f.FilePath,
        f.LineStart,
        f.LineEnd,
        f.EvidenceType,
        f.EvidenceHash,
        f.AnalyzerName,
        f.AnalyzerVersion,
        f.RemediationHint,
        f.LifecycleStatus.ToString(),
        f.CreatedAtUtc);
}
