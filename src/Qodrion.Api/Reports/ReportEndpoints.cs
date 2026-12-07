using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Reports;

public static class ReportEndpoints
{
    public static void MapReportEndpoints(this WebApplication app)
    {
        // QODR-0097 — daha önce tenant kontrolü yoktu: herhangi bir
        // authenticated Admin/Reviewer başka bir tenant'ın ScanRun'ı için
        // rapor üretimi başlatabiliyordu.
        app.MapPost("/api/reports", async (
            StartReportRequest request, QodrionDbContext db, ReportGenerationQueue queue, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var scanRun = await db.ScanRuns.FindAsync(request.ScanRunId);
            if (scanRun is null || await TenantOwnership.ScanRunTenantIdAsync(db, request.ScanRunId) != tenantId)
            {
                return Results.NotFound(new { message = "ScanRun not found." });
            }

            if (!Enum.TryParse<ReportFormat>(request.Format, ignoreCase: true, out var format))
            {
                return Results.BadRequest(new { message = $"Invalid format: {request.Format}" });
            }

            var report = new Report
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                Format = format,
                Status = ReportStatus.Queued,
            };

            db.Reports.Add(report);
            await db.SaveChangesAsync();

            await queue.EnqueueAsync(report.Id);

            return Results.Created($"/api/reports/{report.Id}", ToResponse(report));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        app.MapGet("/api/scans/{scanId:guid}/reports", async (Guid scanId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            var reports = await db.Reports
                .Where(r => r.ScanRunId == scanId)
                .OrderByDescending(r => r.CreatedAtUtc)
                .ToListAsync();

            return Results.Ok(reports.Select(ToResponse));
        }).RequireAuthorization();

        app.MapGet("/api/reports/{reportId:guid}", async (Guid reportId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var report = await db.Reports.FindAsync(reportId);
            if (report is null || await TenantOwnership.ReportTenantIdAsync(db, reportId) != tenantId)
            {
                return Results.NotFound();
            }

            return Results.Ok(ToResponse(report));
        }).RequireAuthorization();

        // QODR-0096 — tenant kontrolü olmadan bu uç, başka bir tenant'ın
        // rapor dosyasının doğrudan indirilmesine izin veriyordu.
        app.MapGet("/api/reports/{reportId:guid}/download", async (Guid reportId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var report = await db.Reports.FindAsync(reportId);
            if (report is null || await TenantOwnership.ReportTenantIdAsync(db, reportId) != tenantId)
            {
                return Results.NotFound();
            }

            if (report.Status == ReportStatus.Completed && (report.FilePath is null || !File.Exists(report.FilePath)))
            {
                return Results.Conflict(new { message = "Rapor dosyası sunucuda bulunamadı (sunucu yeniden kurulurken silinmiş olabilir). Bu raporu silip yeniden oluşturun." });
            }

            if (report.Status != ReportStatus.Completed || report.FilePath is null || !File.Exists(report.FilePath))
            {
                return Results.Conflict(new { message = $"Report is not ready for download (status: {report.Status})." });
            }

            var contentType = report.Format switch
            {
                ReportFormat.Markdown => "text/markdown",
                ReportFormat.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ReportFormat.Pdf => "application/pdf",
                _ => "application/octet-stream",
            };

            var bytes = await File.ReadAllBytesAsync(report.FilePath);
            return Results.File(bytes, contentType, Path.GetFileName(report.FilePath));
        }).RequireAuthorization();

        // Rapor kaydını ve diskteki dosyasını siler. Üretimi süren (Queued/Generating) rapor silinemez: arka plan işçisi kaydı kullanıyor.
        app.MapDelete("/api/reports/{reportId:guid}", async (Guid reportId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var report = await db.Reports.FindAsync(reportId);
            if (report is null || await TenantOwnership.ReportTenantIdAsync(db, reportId) != tenantId)
            {
                return Results.NotFound();
            }

            if (report.Status is ReportStatus.Queued or ReportStatus.Generating)
            {
                return Results.Conflict(new { message = "Üretimi süren rapor silinemez; tamamlanmasını veya başarısız olmasını bekleyin." });
            }

            var filePath = report.FilePath;
            db.Reports.Remove(report);
            await db.SaveChangesAsync();

            if (!string.IsNullOrWhiteSpace(filePath))
            {
                try { File.Delete(filePath); } catch (Exception) { /* dosya zaten yok/erişilemiyor: kayıt silindi */ }
            }

            return Results.NoContent();
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // QODR-0097 — daha önce tenant kontrolü yoktu.
        app.MapPost("/api/reports/{reportId:guid}/retry", async (
            Guid reportId, QodrionDbContext db, ReportGenerationQueue queue, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var report = await db.Reports.FindAsync(reportId);
            if (report is null || await TenantOwnership.ReportTenantIdAsync(db, reportId) != tenantId)
            {
                return Results.NotFound();
            }

            if (report.Status != ReportStatus.Failed)
            {
                return Results.Conflict(new { message = "Only Failed reports can be retried." });
            }

            report.Status = ReportStatus.Queued;
            report.FailureReason = null;
            await db.SaveChangesAsync();

            await queue.EnqueueAsync(report.Id);

            return Results.Ok(ToResponse(report));
        }).RequireAuthorization(Policies.AdminOrReviewer);
    }

    private static ReportResponse ToResponse(Report r) => new(
        r.Id, r.ScanRunId, r.Format.ToString(), r.Status.ToString(), r.FailureReason,
        r.GeneratedAtUtc, r.TemplateVersion, r.CreatedAtUtc);
}
