using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Qodrion.Messaging;

/// <summary>
/// QODR-0178 — Worker ve Windows Agent için OpenTelemetry (metrik + iz). Api ile aynı sözleşme: <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> verilirse OTLP'ye
/// aktarılır; verilmezse toplanır ama dışarı gönderilmez (yerel/dev'de sıfır yapılandırma). Yalnızca Worker ve Agent'a kaynak olarak bağlanır.
/// </summary>
public static class TelemetryExtensions
{
    public static IServiceCollection AddQodrionTelemetry(
        this IServiceCollection services, IConfiguration configuration, string serviceName, string[] meters, string[] activitySources)
    {
        var otel = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithMetrics(metrics =>
            {
                metrics.AddHttpClientInstrumentation().AddRuntimeInstrumentation();
                foreach (var meter in meters)
                {
                    metrics.AddMeter(meter);
                }
            })
            .WithTracing(tracing =>
            {
                tracing.AddHttpClientInstrumentation();
                foreach (var source in activitySources)
                {
                    tracing.AddSource(source);
                }
            });

        if (!string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            otel.UseOtlpExporter();
        }

        return services;
    }
}
