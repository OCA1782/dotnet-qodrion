using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Qodrion.Messaging;

/// <summary>
/// QODR-0165 — mesaj başlığındaki korelasyon kimliği (<c>x-correlation-id</c>) tüketici tarafında log scope'una girer;
/// böylece API isteğinden Worker işlemine kadar aynı kimlikle log araması yapılabilir. Api, Worker ve Agent'a
/// kaynak olarak bağlanır.
/// </summary>
public static class Correlation
{
    public const string HeaderName = "x-correlation-id";

    public static string? Read(IReadOnlyBasicProperties? properties)
    {
        if (properties?.Headers is null || !properties.Headers.TryGetValue(HeaderName, out var value))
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

    /// <summary>Korelasyon kimliği varsa loglara scope olarak ekler; yoksa no-op disposable döner.</summary>
    public static IDisposable? BeginScope(ILogger logger, IReadOnlyBasicProperties? properties)
    {
        var id = Read(properties);
        return id is null ? null : logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id });
    }
}
