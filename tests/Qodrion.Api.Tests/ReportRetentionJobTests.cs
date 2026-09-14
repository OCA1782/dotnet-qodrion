using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Reports;
using Xunit;

namespace Qodrion.Api.Tests;

public class ReportRetentionJobTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static async Task<(Guid tenantId, Guid projectId, Guid scanRunId)> SeedScanRunAsync(QodrionDbContext db)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id };

        db.AddRange(tenant, project, scanRun);
        await db.SaveChangesAsync();
        return (tenant.Id, project.Id, scanRun.Id);
    }

    [Fact]
    public async Task RunOnceAsync_DeletesReportsOlderThanRetention_IncludingFile()
    {
        await using var db = CreateContext();
        var (_, _, scanRunId) = await SeedScanRunAsync(db);

        var tempFile = Path.GetTempFileName();
        await File.WriteAllTextAsync(tempFile, "old report content");

        var oldReport = new Report
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRunId,
            Format = ReportFormat.Markdown,
            Status = ReportStatus.Completed,
            FilePath = tempFile,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-200),
        };

        db.Reports.Add(oldReport);
        await db.SaveChangesAsync();

        try
        {
            var deletedCount = await ReportRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(180));

            Assert.Equal(1, deletedCount);
            Assert.False(await db.Reports.AnyAsync(r => r.Id == oldReport.Id));
            Assert.False(File.Exists(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task RunOnceAsync_DoesNotTouchReportsWithinRetention()
    {
        await using var db = CreateContext();
        var (_, _, scanRunId) = await SeedScanRunAsync(db);

        var recentReport = new Report
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRunId,
            Format = ReportFormat.Pdf,
            Status = ReportStatus.Completed,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-10),
        };

        db.Reports.Add(recentReport);
        await db.SaveChangesAsync();

        var deletedCount = await ReportRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(180));

        Assert.Equal(0, deletedCount);
        Assert.True(await db.Reports.AnyAsync(r => r.Id == recentReport.Id));
    }

    [Fact]
    public async Task RunOnceAsync_WithNoFilePath_DeletesRowWithoutThrowing()
    {
        await using var db = CreateContext();
        var (_, _, scanRunId) = await SeedScanRunAsync(db);

        var oldReport = new Report
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRunId,
            Format = ReportFormat.Docx,
            Status = ReportStatus.Failed,
            FilePath = null,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-181),
        };

        db.Reports.Add(oldReport);
        await db.SaveChangesAsync();

        var deletedCount = await ReportRetentionJob.RunOnceAsync(db, TimeSpan.FromDays(180));

        Assert.Equal(1, deletedCount);
        Assert.False(await db.Reports.AnyAsync(r => r.Id == oldReport.Id));
    }
}
