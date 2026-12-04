using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

namespace Qodrion.Api.Reports;

/// <summary>
/// v6.1 bölüm 13 — 180 günden eski `Report` kayıtlarını (ve varsa
/// ilişkili dosyalarını) temizler. `SuppressionExpiryJob` (QODR-0029)
/// ile aynı desen: günlük `BackgroundService` + test edilebilir statik
/// `RunOnceAsync`. `Report`, `AuditLog`'un aksine append-only değildir;
/// bu nedenle burada gerçek silme (DB satırı + dosya) uygulanır.
/// </summary>
public class ReportRetentionJob(
    IServiceScopeFactory scopeFactory, ILogger<ReportRetentionJob> logger,
    Microsoft.Extensions.Options.IOptions<RetentionOptions>? retention = null) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    // QODR-0166 — yapılandırılabilir (Retention:ReportDays); varsayılan v6.1 değeri.
    private TimeSpan RetentionPeriod => TimeSpan.FromDays((retention?.Value ?? new RetentionOptions()).ReportDays);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var deletedCount = await RunOnceAsync(db, RetentionPeriod, stoppingToken);
                if (deletedCount > 0)
                {
                    logger.LogInformation("ReportRetentionJob: {Count} rapor temizlendi.", deletedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // QODR-0159 — host kapanırken yarım kalan iterasyon hata sayılmaz.
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ReportRetentionJob çalışırken hata oluştu.");
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public static async Task<int> RunOnceAsync(QodrionDbContext db, TimeSpan retention, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow - retention;
        var expiredReports = await db.Reports
            .Where(r => r.CreatedAtUtc < cutoff)
            .ToListAsync(cancellationToken);

        foreach (var report in expiredReports)
        {
            if (report.FilePath is not null && File.Exists(report.FilePath))
            {
                File.Delete(report.FilePath);
            }

            db.Reports.Remove(report);
        }

        await db.SaveChangesAsync(cancellationToken);
        return expiredReports.Count;
    }
}
