using Microsoft.Extensions.Options;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Reports;

/// <summary>
/// `ReportGenerationQueue`'yu tüketen arka plan işleyici. Her rapor
/// bağımsız işlenir; bir raporun üretimi başarısız olursa yalnızca o
/// rapor `Failed` olur, kuyruğun geri kalanı etkilenmez.
/// </summary>
public class ReportGenerationWorker(
    ReportGenerationQueue queue,
    IServiceScopeFactory scopeFactory,
    IOptions<ReportsOptions> options,
    ILogger<ReportGenerationWorker> logger) : BackgroundService
{
    private readonly ReportsOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var reportId in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await ProcessAsync(reportId, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Rapor üretimi sırasında beklenmeyen hata: ReportId={ReportId}", reportId);
            }
        }
    }

    private async Task ProcessAsync(Guid reportId, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var aiProviderResolver = scope.ServiceProvider.GetRequiredService<IAiProviderResolver>();

        var report = await db.Reports.FindAsync([reportId], cancellationToken);
        if (report is null)
        {
            logger.LogWarning("ReportGenerationWorker: Report bulunamadı (ReportId={ReportId}).", reportId);
            return;
        }

        report.Status = ReportStatus.Generating;
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            var model = await ReportContentBuilder.BuildAsync(db, report.ScanRunId, aiProviderResolver, logger, cancellationToken);
            var renderer = GetRenderer(report.Format);
            var filePath = await renderer.RenderAsync(model, _options.StorageRoot, cancellationToken);

            report.FilePath = filePath;
            report.GeneratedAtUtc = DateTime.UtcNow;
            report.FailureReason = null;
            report.Status = ReportStatus.Completed;
        }
        catch (Exception ex)
        {
            report.Status = ReportStatus.Failed;
            report.FailureReason = ex.Message;
            logger.LogError(ex, "Rapor üretimi başarısız: ReportId={ReportId}", reportId);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static IReportRenderer GetRenderer(ReportFormat format) => format switch
    {
        ReportFormat.Markdown => new MarkdownReportRenderer(),
        ReportFormat.Docx => new DocxReportRenderer(),
        ReportFormat.Pdf => new PdfReportRenderer(),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };
}
