using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Reports;
using Xunit;

namespace Qodrion.Api.Tests;

public class ArtifactRetentionJobTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static async Task<(Guid tenantId, Guid projectId)> SeedTenantAndProjectAsync(QodrionDbContext db)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        db.AddRange(tenant, project);
        await db.SaveChangesAsync();
        return (tenant.Id, project.Id);
    }

    [Fact]
    public async Task RunRawAnalyzerOutputSweepAsync_DeletesRowsOlderThanRetention()
    {
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var oldOutput = new RawAnalyzerOutput
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            TenantId = tenantId,
            RawFindingsJson = "[]",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-31),
        };
        db.AddRange(scanRun, oldOutput);
        await db.SaveChangesAsync();

        var deletedCount = await ArtifactRetentionJob.RunRawAnalyzerOutputSweepAsync(db, TimeSpan.FromDays(30));

        Assert.Equal(1, deletedCount);
        Assert.False(await db.RawAnalyzerOutputs.AnyAsync(r => r.Id == oldOutput.Id));
    }

    [Fact]
    public async Task RunRawAnalyzerOutputSweepAsync_DoesNotTouchRowsWithinRetention()
    {
        await using var db = CreateContext();
        var (tenantId, projectId) = await SeedTenantAndProjectAsync(db);
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var recentOutput = new RawAnalyzerOutput
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            TenantId = tenantId,
            RawFindingsJson = "[]",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-5),
        };
        db.AddRange(scanRun, recentOutput);
        await db.SaveChangesAsync();

        var deletedCount = await ArtifactRetentionJob.RunRawAnalyzerOutputSweepAsync(db, TimeSpan.FromDays(30));

        Assert.Equal(0, deletedCount);
        Assert.True(await db.RawAnalyzerOutputs.AnyAsync(r => r.Id == recentOutput.Id));
    }

    [Fact]
    public async Task RunScanArtifactSweepAsync_ClearsFileHashesJson_ButKeepsScanRun()
    {
        await using var db = CreateContext();
        var (_, projectId) = await SeedTenantAndProjectAsync(db);
        var oldScanRun = new ScanRun
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Status = ScanStatus.Completed,
            ScoreSummaryJson = "{}",
            FileHashesJson = """{"a.cs":"hash"}""",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-8),
        };
        db.ScanRuns.Add(oldScanRun);
        await db.SaveChangesAsync();

        var clearedCount = await ArtifactRetentionJob.RunScanArtifactSweepAsync(db, TimeSpan.FromDays(7));

        Assert.Equal(1, clearedCount);
        var reloaded = await db.ScanRuns.FindAsync(oldScanRun.Id);
        Assert.Null(reloaded!.FileHashesJson);
        Assert.Equal("{}", reloaded.ScoreSummaryJson);
        Assert.Equal(ScanStatus.Completed, reloaded.Status);
    }

    [Fact]
    public async Task RunScanArtifactSweepAsync_DoesNotTouchRecentScanRuns()
    {
        await using var db = CreateContext();
        var (_, projectId) = await SeedTenantAndProjectAsync(db);
        var recentScanRun = new ScanRun
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Status = ScanStatus.Completed,
            FileHashesJson = """{"a.cs":"hash"}""",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
        };
        db.ScanRuns.Add(recentScanRun);
        await db.SaveChangesAsync();

        var clearedCount = await ArtifactRetentionJob.RunScanArtifactSweepAsync(db, TimeSpan.FromDays(7));

        Assert.Equal(0, clearedCount);
        var reloaded = await db.ScanRuns.FindAsync(recentScanRun.Id);
        Assert.NotNull(reloaded!.FileHashesJson);
    }

    [Fact]
    public async Task RunScanArtifactSweepAsync_IgnoresScanRunsWithNoFileHashesJson()
    {
        await using var db = CreateContext();
        var (_, projectId) = await SeedTenantAndProjectAsync(db);
        var oldScanRunWithoutHashes = new ScanRun
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Status = ScanStatus.Completed,
            FileHashesJson = null,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-30),
        };
        db.ScanRuns.Add(oldScanRunWithoutHashes);
        await db.SaveChangesAsync();

        var clearedCount = await ArtifactRetentionJob.RunScanArtifactSweepAsync(db, TimeSpan.FromDays(7));

        Assert.Equal(0, clearedCount);
    }
}
