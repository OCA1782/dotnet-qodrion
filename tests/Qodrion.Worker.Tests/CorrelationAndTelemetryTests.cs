using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Qodrion.Messaging;
using Qodrion.Tests.Shared;
using RabbitMQ.Client;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0178 — korelasyon yayılımı (ortam değer + başlıklar), W3C iz bağlama ve Worker metrikleri.</summary>
public class CorrelationAndTelemetryTests
{
    private static BasicProperties Incoming(string? correlation, string? traceparent = null)
    {
        var headers = new Dictionary<string, object?>();
        if (correlation is not null)
        {
            headers[Correlation.HeaderName] = System.Text.Encoding.UTF8.GetBytes(correlation); // RabbitMQ başlıkları byte[] gelir
        }

        if (traceparent is not null)
        {
            headers[Correlation.TraceParentHeader] = traceparent;
        }

        return new BasicProperties { Headers = headers };
    }

    private static string? HeaderOf(BasicProperties p, string name) => p.Headers is not null && p.Headers.TryGetValue(name, out var v) ? v as string : null;

    // ------------------------------------------------------------------ ortam korelasyonu

    [Fact]
    public void BeginScope_SetsTheAmbientId_AndRestoresItOnDispose()
    {
        var logger = new CapturingLogger<CorrelationAndTelemetryTests>();
        Assert.Null(Correlation.Current);

        using (Correlation.BeginScope(logger, Incoming("abc-123")))
        {
            Assert.Equal("abc-123", Correlation.Current);
            logger.LogInformation("içeride");
        }

        Assert.Null(Correlation.Current);
        Assert.True(logger.HasCorrelationScope("içeride", "abc-123"));
    }

    [Fact]
    public void BeginScope_WithoutAnId_ReturnsNull_AndLeavesTheAmbientUntouched()
    {
        var logger = new CapturingLogger<CorrelationAndTelemetryTests>();

        Assert.Null(Correlation.BeginScope(logger, Incoming(null)));
        Assert.Null(Correlation.BeginScope(logger, null));
        Assert.Null(Correlation.Current);
    }

    [Fact]
    public void NestedScopes_RestoreThePreviousId_AndDoubleDisposeIsHarmless()
    {
        var logger = new CapturingLogger<CorrelationAndTelemetryTests>();
        var outer = Correlation.BeginScope(logger, Incoming("outer"));
        var inner = Correlation.BeginScope(logger, Incoming("inner"));
        Assert.Equal("inner", Correlation.Current);

        inner!.Dispose();
        inner.Dispose();
        Assert.Equal("outer", Correlation.Current);

        outer!.Dispose();
        Assert.Null(Correlation.Current);
    }

    [Fact]
    public async Task TheAmbientId_FlowsAcrossAwaits_ButNotAcrossUnrelatedParallelHandlers()
    {
        var logger = new CapturingLogger<CorrelationAndTelemetryTests>();

        async Task<string?> Handle(string id)
        {
            using var scope = Correlation.BeginScope(logger, Incoming(id));
            await Task.Delay(30);
            await Task.Yield();
            return Correlation.Current;
        }

        var results = await Task.WhenAll(Handle("A"), Handle("B"), Handle("C"));

        Assert.Equal(["A", "B", "C"], results); // eşzamanlı mesaj işleyicileri birbirinin kimliğini görmez
        Assert.Null(Correlation.Current);
    }

    // ------------------------------------------------------------------ yayın başlıkları

    [Fact]
    public void PublishProperties_CarryTheAmbientCorrelationId_Persistently()
    {
        using var scope = Correlation.BeginScope(new CapturingLogger<CorrelationAndTelemetryTests>(), Incoming("corr-1"));

        var props = Correlation.PublishProperties();

        Assert.Equal("corr-1", HeaderOf(props, Correlation.HeaderName));
        Assert.True(props.Persistent);
        Assert.Equal("application/json", props.ContentType);
    }

    [Fact]
    public void PublishProperties_PreferAnExplicitId_AndHaveNoHeadersWhenThereIsNothingToCarry()
    {
        Assert.Null(Correlation.PublishProperties().Headers);

        using var scope = Correlation.BeginScope(new CapturingLogger<CorrelationAndTelemetryTests>(), Incoming("ambient"));
        Assert.Equal("explicit", HeaderOf(Correlation.PublishProperties("explicit"), Correlation.HeaderName));
    }

    [Fact]
    public void PublishProperties_InjectTheW3CTraceParent_OfTheCurrentActivity()
    {
        using var source = new ActivitySource("test.publish");
        using var listener = new ActivityListener { ShouldListenTo = _ => true, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("publish");

        var props = Correlation.PublishProperties();

        var traceparent = HeaderOf(props, Correlation.TraceParentHeader);
        Assert.NotNull(traceparent);
        Assert.StartsWith("00-" + activity!.TraceId, traceparent);
        Assert.Contains(activity.SpanId.ToString(), traceparent);
    }

    // ------------------------------------------------------------------ tüketici span'ı

    [Fact]
    public void StartConsume_JoinsThePublishersTrace_AndTagsTheCorrelationId()
    {
        using var source = new ActivitySource("test.consume");
        using var listener = new ActivityListener { ShouldListenTo = _ => true, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData };
        ActivitySource.AddActivityListener(listener);
        const string parent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

        using var activity = Correlation.StartConsume(source, "scan.process", Incoming("corr-9", parent), "q.scan");

        Assert.NotNull(activity);
        Assert.Equal(ActivityKind.Consumer, activity!.Kind);
        Assert.Equal("0af7651916cd43dd8448eb211c80319c", activity.TraceId.ToString());     // yayıncıyla AYNI iz
        Assert.Equal("b7ad6b7169203331", activity.ParentSpanId.ToString());                // doğrudan çocuğu
        Assert.Equal("corr-9", activity.GetTagItem(Correlation.CorrelationTag));
        Assert.Equal("q.scan", activity.GetTagItem("messaging.destination.name"));
    }

    [Fact]
    public void StartConsume_WithoutOrWithABrokenTraceParent_StartsAFreshRootTrace()
    {
        using var source = new ActivitySource("test.consume2");
        using var listener = new ActivityListener { ShouldListenTo = _ => true, Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData };
        ActivitySource.AddActivityListener(listener);

        using (var none = Correlation.StartConsume(source, "x", Incoming("c")))
        {
            Assert.Equal(default, none!.ParentSpanId);
        }

        using (var broken = Correlation.StartConsume(source, "y", Incoming("c", "not-a-traceparent")))
        {
            Assert.Equal(default, broken!.ParentSpanId); // bozuk traceparent yok sayılır (önceki span bitmiş olmalı: Activity.Current boş)
        }
    }

    [Fact]
    public void StartConsume_WithoutAListener_IsANoOp()
    {
        using var source = new ActivitySource("test.nolistener-" + Guid.NewGuid());

        Assert.Null(Correlation.StartConsume(source, "x", Incoming("c")));
    }

    // ------------------------------------------------------------------ OpenTelemetry kaydı

    [Fact]
    public void WorkerRegistration_ConfiguresTelemetry_WithoutRequiringAnOtlpEndpoint()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddLogging();
        services.AddQodrionWorker(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetService<OpenTelemetry.Trace.TracerProvider>());
        Assert.NotNull(provider.GetService<OpenTelemetry.Metrics.MeterProvider>());
    }

    // ------------------------------------------------------------------ metrikler

    [Fact]
    public void WorkerMeter_PublishesTheDocumentedInstruments_WithLowCardinalityTags()
    {
        var seen = new Dictionary<string, List<KeyValuePair<string, object?>[]>>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == WorkerTelemetry.MeterName)
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((i, _, tags, _) =>
        {
            lock (seen)
            {
                (seen.TryGetValue(i.Name, out var list) ? list : seen[i.Name] = []).Add(tags.ToArray());
            }
        });
        listener.Start();

        WorkerTelemetry.ScansProcessed.Add(1, new KeyValuePair<string, object?>("status", "Completed"));
        WorkerTelemetry.AnalyzerFailures.Add(1, new KeyValuePair<string, object?>("analyzer", "X"), new KeyValuePair<string, object?>("kind", "Crashed"));

        Assert.Equal("Completed", seen["qodrion.worker.scans"].Single()[0].Value);
        var failure = seen["qodrion.worker.analyzer.failures"].Single();
        Assert.Equal(["analyzer", "kind"], failure.Select(t => t.Key));
        Assert.All(new[] { "qodrion.worker.scans", "qodrion.worker.analyzer.failures" }, name => Assert.DoesNotContain(seen[name].SelectMany(t => t), t => t.Key.EndsWith("_id")));
    }
}
