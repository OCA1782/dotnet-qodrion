using System.Diagnostics.Metrics;

namespace Qodrion.Api.Observability;

/// <summary>
/// QODR-0165 — uygulama metrikleri (OpenTelemetry/Prometheus uyumlu). Sessiz kayıp sınıfı artık SAYILIR:
/// outbox'ta bekleyen/başarısız/vazgeçilen mesajlar ve takılı iş bekçisinin kapattığı işler izlenebilir.
/// </summary>
public static class QodrionMetrics
{
    public const string MeterName = "Qodrion.Api";
    public const string ActivitySourceName = "Qodrion.Api";

    /// <summary>QODR-0178 — outbox yayını ve sonuç tüketicileri için iz kaynağı.</summary>
    public static readonly System.Diagnostics.ActivitySource Source = new(ActivitySourceName);

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> OutboxDelivered = Meter.CreateCounter<long>("qodrion.outbox.delivered", description: "Broker'a teslim edilen outbox mesajları");
    public static readonly Counter<long> OutboxFailed = Meter.CreateCounter<long>("qodrion.outbox.failed", description: "Başarısız teslim denemeleri");
    public static readonly Counter<long> OutboxAbandoned = Meter.CreateCounter<long>("qodrion.outbox.abandoned", description: "Azami denemeden sonra vazgeçilen mesajlar");
    public static readonly Counter<long> StuckJobsFailed = Meter.CreateCounter<long>("qodrion.stuckjobs.failed", description: "Takılı iş bekçisinin Failed yaptığı işler");
    public static readonly Histogram<double> OutboxDeliveryDelaySeconds = Meter.CreateHistogram<double>("qodrion.outbox.delivery_delay", unit: "s", description: "Mesajın yazılmasından teslimine geçen süre");

    private static long _pending;

    /// <summary>Dispatcher her turda günceller; gauge bu son bilinen değeri okur (DB'ye metrik çağrısı yapmaz).</summary>
    public static void SetPendingOutbox(long value) => Interlocked.Exchange(ref _pending, value);

    private static readonly ObservableGauge<long> PendingGauge =
        Meter.CreateObservableGauge("qodrion.outbox.pending", () => Interlocked.Read(ref _pending), description: "Bekleyen (teslim edilmemiş) outbox mesajı sayısı");

    /// <summary>Statik alan başlatmasını (gauge kaydını) garanti eder.</summary>
    public static void Touch() => _ = PendingGauge;
}
