using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class ReportTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task Report_PersistsAndLoadsWithScanRunRelationship()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var report = new Report
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            Format = ReportFormat.Pdf,
            Status = ReportStatus.Queued,
        };

        db.AddRange(tenant, project, scanRun, report);
        await db.SaveChangesAsync();

        var reloaded = await db.ScanRuns
            .AsNoTracking()
            .Include(s => s.Reports)
            .SingleAsync(s => s.Id == scanRun.Id);

        var reloadedReport = Assert.Single(reloaded.Reports);
        Assert.Equal(ReportFormat.Pdf, reloadedReport.Format);
        Assert.Equal(ReportStatus.Queued, reloadedReport.Status);
        Assert.Equal("1.0", reloadedReport.TemplateVersion);
        Assert.Null(reloadedReport.FilePath);
    }

    [Fact]
    public async Task DeletingScanRun_CascadesToReports()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id };
        var report = new Report { Id = Guid.NewGuid(), ScanRunId = scanRun.Id, Format = ReportFormat.Markdown };

        db.AddRange(tenant, project, scanRun, report);
        await db.SaveChangesAsync();

        db.ScanRuns.Remove(scanRun);
        await db.SaveChangesAsync();

        Assert.Empty(db.Reports);
    }

    [Fact]
    public async Task MultipleReports_ForSameScanRun_AreAllowed()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id };

        db.AddRange(
            tenant, project, scanRun,
            new Report { Id = Guid.NewGuid(), ScanRunId = scanRun.Id, Format = ReportFormat.Markdown },
            new Report { Id = Guid.NewGuid(), ScanRunId = scanRun.Id, Format = ReportFormat.Docx },
            new Report { Id = Guid.NewGuid(), ScanRunId = scanRun.Id, Format = ReportFormat.Pdf });

        await db.SaveChangesAsync();

        var count = await db.Reports.CountAsync(r => r.ScanRunId == scanRun.Id);
        Assert.Equal(3, count);
    }
}
