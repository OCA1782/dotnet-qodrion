using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Qodrion.WindowsAgent;

/// <summary>QODR-0178 — Windows Agent metrikleri ve izleri.</summary>
public static class AgentTelemetry
{
    public const string MeterName = "Qodrion.WindowsAgent";
    public const string ActivitySourceName = "Qodrion.WindowsAgent";

    public static readonly ActivitySource Source = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> Builds = Meter.CreateCounter<long>("qodrion.agent.builds", description: "İşlenen build istekleri (status)");
    public static readonly Histogram<double> BuildDurationSeconds = Meter.CreateHistogram<double>("qodrion.agent.build.duration", unit: "s", description: "Build süresi");
    public static readonly Counter<long> Heartbeats = Meter.CreateCounter<long>("qodrion.agent.heartbeats", description: "Yayınlanan heartbeat'ler");
}
