using System.Text.RegularExpressions;

namespace Qodrion.Api.Observability;

/// <summary>
/// QODR-0165 — KORELASYON KİMLİĞİ: bir isteği, ürettiği RabbitMQ mesajlarını ve Worker işlemlerini tek kimlikle
/// izlemeyi sağlar. İstemci <c>X-Correlation-Id</c> verebilir (geçerliyse kullanılır); yoksa üretilir. Yanıtta
/// geri döner, loglara scope olarak girer, outbox satırına ve mesaj başlığına (<c>x-correlation-id</c>) yazılır.
/// </summary>
public static partial class CorrelationId
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ItemKey = "Qodrion.CorrelationId";

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex Valid();

    public static string Resolve(string? incoming) =>
        incoming is not null && Valid().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");

    public static string? Current(IHttpContextAccessor accessor) =>
        accessor.HttpContext?.Items[ItemKey] as string;
}

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var id = CorrelationId.Resolve(context.Request.Headers[CorrelationId.HeaderName].FirstOrDefault());
        context.Items[CorrelationId.ItemKey] = id;
        context.Response.Headers[CorrelationId.HeaderName] = id;
        System.Diagnostics.Activity.Current?.SetTag("qodrion.correlation_id", id);
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
        {
            await next(context);
        }
    }
}
