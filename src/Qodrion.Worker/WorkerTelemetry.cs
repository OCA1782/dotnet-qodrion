using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Qodrion.Worker;

/// <summary>
/// QODR-0178 — Worker metrikleri ve izleri (Api'deki <c>QodrionMetrics</c> eşdeğeri). Etiketler düşük kardinalitelidir (durum/analyzer/tür; kimlik YOK).
/// </summary>
public static class WorkerTelemetry
{
    public const string MeterName = "Qodrion.Worker";
    public const string ActivitySourceName = "Qodrion.Worker";

    public static readonly ActivitySource Source = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> ScansProcessed = Meter.CreateCounter<long>("qodrion.worker.scans", description: "İşlenen tarama istekleri (status: Completed/PartialCompleted/Failed)");
    public static readonly Histogram<double> ScanDurationSeconds = Meter.CreateHistogram<double>("qodrion.worker.scan.duration", unit: "s", description: "Bir tarama isteğinin işlenme süresi");
    public static readonly Histogram<long> ScanFindings = Meter.CreateHistogram<long>("qodrion.worker.scan.findings", description: "Tarama başına üretilen bulgu sayısı");
    public static readonly Counter<long> AnalyzerFailures = Meter.CreateCounter<long>("qodrion.worker.analyzer.failures", description: "Başarısız analyzer'lar (analyzer, kind: Crashed/TimedOut/OutOfMemory/…)");
    public static readonly Counter<long> BuildTests = Meter.CreateCounter<long>("qodrion.worker.buildtest", description: "Build/test doğrulamaları (outcome)");
    public static readonly Counter<long> DryRuns = Meter.CreateCounter<long>("qodrion.worker.remediation.dryruns", description: "Remediation dry-run'ları (status, build_outcome)");
    public static readonly Counter<long> Fingerprints = Meter.CreateCounter<long>("qodrion.worker.fingerprints", description: "Proje parmak izi işlemleri (supported)");
    public static readonly Counter<long> AgentResults = Meter.CreateCounter<long>("qodrion.worker.agent.results", description: "Windows Agent'tan alınan build sonuçları");
}
