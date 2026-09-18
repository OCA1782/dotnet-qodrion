using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

namespace Qodrion.Api.Auth;

/// <summary>
/// QODR-0096 — Scans/Findings/Reports/Remediation altında doğrudan bir
/// `TenantId` sütunu olmayan ama bir `Project`/`RemediationPlan` üzerinden
/// zincirleme tenant'a bağlı entity'ler için ortak sahiplik sorguları.
/// Her metot, kayıt yoksa `null` döner (var olup olmadığını sızdırmamak
/// için çağıran taraf bunu her zaman `404`'e çevirmeli, `403`'e değil).
/// </summary>
public static class TenantOwnership
{
    public static Task<Guid?> ScanRunTenantIdAsync(QodrionDbContext db, Guid scanRunId) =>
        db.ScanRuns
            .Where(s => s.Id == scanRunId)
            .Select(s => (Guid?)s.Project!.TenantId)
            .FirstOrDefaultAsync();

    public static Task<Guid?> FindingTenantIdAsync(QodrionDbContext db, Guid findingId) =>
        db.Findings
            .Where(f => f.Id == findingId)
            .Select(f => (Guid?)f.ScanRun!.Project!.TenantId)
            .FirstOrDefaultAsync();

    public static Task<Guid?> ReportTenantIdAsync(QodrionDbContext db, Guid reportId) =>
        db.Reports
            .Where(r => r.Id == reportId)
            .Select(r => (Guid?)r.ScanRun!.Project!.TenantId)
            .FirstOrDefaultAsync();

    public static Task<Guid?> PatchRunTenantIdAsync(QodrionDbContext db, Guid patchRunId) =>
        db.PatchRuns
            .Where(p => p.Id == patchRunId)
            .Select(p => (Guid?)p.RemediationPlan!.TenantId)
            .FirstOrDefaultAsync();

    public static Task<Guid?> RemediationPlanTenantIdAsync(QodrionDbContext db, Guid remediationPlanId) =>
        db.RemediationPlans
            .Where(p => p.Id == remediationPlanId)
            .Select(p => (Guid?)p.TenantId)
            .FirstOrDefaultAsync();
}
