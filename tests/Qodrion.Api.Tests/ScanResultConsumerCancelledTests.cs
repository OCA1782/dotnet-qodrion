using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0105 — Worker'ın DB erişimi yok ve teslim edilmiş bir RabbitMQ
/// mesajı geri çekilemez, bu yüzden bir scan iptal edildikten sonra da
/// Worker sonucu üretmeye devam edebilir. Bu geç gelen sonuç görmezden
/// gelinmeli: durum değişmemeli, hiçbir Finding/RiskScore persist
/// edilmemeli.
/// </summary>
public class ScanResultConsumerCancelledTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task HandleMessageAsync_ForCancelledScanRun_IgnoresLateResult()
    {
        await using var db = CreateContext();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var finishedAt = DateTime.UtcNow.AddMinutes(-1);
        var scanRun = new ScanRun
        {
            Id = Guid.NewGuid(),
            ProjectId = project.Id,
            Status = ScanStatus.Cancelled,
            FinishedAtUtc = finishedAt,
        };
        db.AddRange(tenant, project, scanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(scanRun.Id, project.Id, "Completed", null, null,
        [
            new ScanFindingMessage("QD-DOTNET-SEC-001", "Hardcoded secret", "Security", "Critical", "Medium",
                "src/Settings.cs", 5, 5, "redacted", "hash", "GitleaksSecretScanner", "1.0.0", null),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var reloaded = await db.ScanRuns.FindAsync(scanRun.Id);
        Assert.Equal(ScanStatus.Cancelled, reloaded!.Status);
        Assert.Equal(finishedAt, reloaded.FinishedAtUtc);

        var findings = await db.Findings.Where(f => f.ScanRunId == scanRun.Id).ToListAsync();
        Assert.Empty(findings);

        var riskScores = await db.RiskScores.Where(r => r.ScanRunId == scanRun.Id).ToListAsync();
        Assert.Empty(riskScores);
    }
}
