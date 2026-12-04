using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;

namespace Qodrion.Api.Ai;

/// <summary>
/// v6.1 bölüm 13 — "Prompt metadata log: 90 gün; Redacted snippet: 90
/// gün." 90 günden eski `PromptRun` kayıtlarını temizler.
/// `SuppressionExpiryJob`/`ReportRetentionJob` ile aynı desen: günlük
/// `BackgroundService` + test edilebilir statik `RunOnceAsync`.
/// `PromptRun` zaten yalnızca metadata/hash tutuyor — silinecek ayrı bir
/// dosya yok (Report'un aksine).
/// </summary>
public class PromptRunRetentionJob(
    IServiceScopeFactory scopeFactory, ILogger<PromptRunRetentionJob> logger,
    Microsoft.Extensions.Options.IOptions<RetentionOptions>? retention = null) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    // QODR-0166 — yapılandırılabilir (Retention:PromptRunDays); varsayılan v6.1 değeri.
    private TimeSpan RetentionPeriod => TimeSpan.FromDays((retention?.Value ?? new RetentionOptions()).PromptRunDays);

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
                    logger.LogInformation("PromptRunRetentionJob: {Count} kayıt temizlendi.", deletedCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // QODR-0159 — host kapanırken yarım kalan iterasyon hata sayılmaz.
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "PromptRunRetentionJob çalışırken hata oluştu.");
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
        var expired = await db.PromptRuns
            .Where(p => p.CreatedAtUtc < cutoff)
            .ToListAsync(cancellationToken);

        db.PromptRuns.RemoveRange(expired);
        await db.SaveChangesAsync(cancellationToken);

        return expired.Count;
    }
}
