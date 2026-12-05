using System.Diagnostics;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Qodrion.Messaging;

/// <summary>
/// QODR-0165/0178 — KORELASYON + İZ YAYILIMI. Mesaj başlığındaki korelasyon kimliği (<c>x-correlation-id</c>) tüketici tarafında log scope'una girer VE bir
/// "ortam" (AsyncLocal) değer olarak taşınır; o işlemeden yayınlanan HER mesaj (Worker→API sonuçları, Agent isteği…) aynı kimliği başlıkta otomatik taşır.
/// Böylece API isteği → outbox → Worker → sonuç mesajı → API tüketicisi zinciri tek kimlikle loglarda izlenir. Ayrıca W3C <c>traceparent</c> başlığı
/// yayılır: tüketici span'ı yayıncının span'ının çocuğu olur (OpenTelemetry iz zinciri). Api, Worker ve Agent'a kaynak olarak bağlanır.
/// </summary>
public static class Correlation
{
    public const string HeaderName = "x-correlation-id";
    public const string TraceParentHeader = "traceparent";
    public const string TraceStateHeader = "tracestate";
    public const string CorrelationTag = "qodrion.correlation_id";

    private static readonly AsyncLocal<string?> Ambient = new();

    /// <summary>İçinde bulunulan mesaj işlemenin korelasyon kimliği (yoksa null).</summary>
    public static string? Current => Ambient.Value;

    public static string? Read(IReadOnlyBasicProperties? properties) => ReadHeader(properties, HeaderName);

    private static string? ReadHeader(IReadOnlyBasicProperties? properties, string name)
    {
        if (properties?.Headers is null || !properties.Headers.TryGetValue(name, out var value))
        {
            return null;
        }

        return value switch
        {
            byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
            string text => text,
            _ => null,
        };
    }

    /// <summary>
    /// Korelasyon kimliği varsa loglara scope olarak ekler VE ortam değeri olarak ayarlar (yayınlanan mesajlar taşır); dönen nesne dispose edilince eski değer geri gelir.
    /// Kimlik yoksa null döner (çağıranlar <c>using var</c> ile null'ı kabul eder).
    /// </summary>
    public static IDisposable? BeginScope(ILogger logger, IReadOnlyBasicProperties? properties)
    {
        var id = Read(properties);
        if (id is null)
        {
            return null;
        }

        var previous = Ambient.Value;
        Ambient.Value = id;
        var logScope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id });
        return new Restore(() =>
        {
            logScope?.Dispose();
            Ambient.Value = previous;
        });
    }

    /// <summary>
    /// Yayınlanacak mesajın özellikleri: korelasyon kimliği (açıkça verilen ?? ortam), geçerli <see cref="Activity"/> varsa <c>traceparent</c>/<c>tracestate</c>.
    /// Başlıksız mesajlarla geriye dönük uyumludur (kimlik/iz yoksa başlık eklenmez).
    /// </summary>
    public static BasicProperties PublishProperties(string? correlationId = null, bool persistent = true, string? contentType = "application/json")
    {
        var headers = new Dictionary<string, object?>();
        var id = correlationId ?? Current;
        if (id is not null)
        {
            headers[HeaderName] = id;
        }

        if (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity)
        {
            headers[TraceParentHeader] = activity.Id;
            if (!string.IsNullOrEmpty(activity.TraceStateString))
            {
                headers[TraceStateHeader] = activity.TraceStateString;
            }
        }

        return new BasicProperties { Persistent = persistent, ContentType = contentType, Headers = headers.Count == 0 ? null : headers };
    }

    /// <summary>
    /// Tüketici span'ı başlatır: gelen <c>traceparent</c> varsa o izin çocuğu, yoksa yeni kök. Korelasyon kimliği span etiketidir
    /// (<c>qodrion.correlation_id</c>) — outbox kuyruğu araya girse bile (HTTP isteği span'ı ile dispatcher span'ı farklı izlerdir) kimlikle birleştirilir.
    /// Dinleyici (OpenTelemetry) yoksa null döner.
    /// </summary>
    public static Activity? StartConsume(ActivitySource source, string name, IReadOnlyBasicProperties? properties, string? queue = null)
    {
        var parent = ReadHeader(properties, TraceParentHeader);
        ActivityContext.TryParse(parent, ReadHeader(properties, TraceStateHeader), out var parentContext);

        var activity = source.StartActivity(name, ActivityKind.Consumer, parentContext);
        if (activity is null)
        {
            return null;
        }

        var id = Read(properties);
        if (id is not null)
        {
            activity.SetTag(CorrelationTag, id);
        }

        if (queue is not null)
        {
            activity.SetTag("messaging.destination.name", queue);
        }

        activity.SetTag("messaging.system", "rabbitmq");
        return activity;
    }

    private sealed class Restore(Action onDispose) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                onDispose();
            }
        }
    }
}
