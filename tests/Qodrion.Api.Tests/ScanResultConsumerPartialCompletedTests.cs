using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0056 — v6.1 bölüm 17 "Performance" satırının "partial result
/// çalışır" kısmı: Worker'dan `Status="PartialCompleted"` gelen bir
/// `ScanCompleted` mesajının, hayatta kalan analyzer'ların bulgularıyla
/// birlikte doğru şekilde persist edildiğini doğrular.
/// </summary>
public class ScanResultConsumerPartialCompletedTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task HandleMessageAsync_PartialCompletedStatus_PersistsStatusAndSurvivingFindings()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.AnalyzerRunning };
        db.AddRange(tenant, project, scanRun);
        await db.SaveChangesAsync();

        // Bir analyzer (ör. RoslynArchitectureAnalyzer) başarısız oldu, ama
        // GitleaksSecretScanner'ın bulgusu hayatta kaldı (bkz. ScanWorker.DetermineStatus).
        var message = new ScanCompleted(scanRun.Id, project.Id, "PartialCompleted", null, null,
        [
            new ScanFindingMessage("QD-DOTNET-SEC-001", "Hardcoded secret", "Security", "Critical", "Medium",
                "src/Settings.cs", 5, 5, "redacted", "hash", "GitleaksSecretScanner", "1.0.0", null),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var reloaded = await db.ScanRuns.FindAsync(scanRun.Id);
        Assert.Equal(ScanStatus.PartialCompleted, reloaded!.Status);

        var findings = await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync();
        var finding = Assert.Single(findings);
        Assert.Equal("QD-DOTNET-SEC-001", finding.RuleId);
    }
}
