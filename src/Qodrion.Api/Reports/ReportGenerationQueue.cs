using System.Threading.Channels;

namespace Qodrion.Api.Reports;

/// <summary>
/// QODR-0031 mimari kararı: rapor üretimi in-process bir kuyrukla
/// işlenir (RabbitMQ/Worker gerekmez — bkz.
/// architecture/report-uretimi-mimarisi.md). Kuyruğa yalnızca
/// üretilecek `Report.Id` eklenir; gerçek iş `ReportGenerationWorker`da
/// yapılır. Uygulama yeniden başlatılırsa bekleyen işler kaybolur (MVP
/// için kabul edilebilir — `retry` endpoint'i ile yeniden tetiklenebilir).
/// </summary>
public class ReportGenerationQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();

    public ValueTask EnqueueAsync(Guid reportId, CancellationToken cancellationToken = default) =>
        _channel.Writer.WriteAsync(reportId, cancellationToken);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken cancellationToken = default) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
