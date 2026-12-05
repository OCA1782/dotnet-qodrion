using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using Xunit;

namespace Qodrion.Tests.Shared;

/// <summary>
/// QODR-0159 — RabbitMQ'ya bağlı BackgroundService'leri (Worker, Windows Agent,
/// Api consumer/publisher'ları) GERÇEK bir broker'a karşı test eden entegrasyon
/// testlerinin ortak desteği. Broker adresi QODRION_TEST_RABBITMQ_HOST (ve
/// opsiyonel _PORT/_USER/_PASS) ortam değişkenlerinden okunur; değişken yoksa
/// bu testler "atlandı" olarak işaretlenir (geliştirici makinesinde broker
/// zorunlu değil). CI'da (.github/workflows/ci.yml) bir RabbitMQ service
/// container'ı her zaman sağlanır, yani orada atlanmazlar.
///
/// Kuyruk adları üretim kodunda sabit olduğundan, bu testler paylaşılan
/// kuyrukları kullanır: "RabbitMq" collection'ı paralel çalışmayı kapatır ve
/// her test başında ilgili kuyrukları temizler.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RabbitMqCollection
{
    public const string Name = "RabbitMq";
}

public sealed class RabbitMqFactAttribute : FactAttribute
{
    public RabbitMqFactAttribute()
    {
        if (!RabbitMqTestSupport.IsConfigured)
        {
            Skip = "RabbitMQ yok: QODRION_TEST_RABBITMQ_HOST ortam değişkenini ayarlayın (CI'da service container sağlanır).";
        }
    }
}

/// <summary>Yalnızca Linux'ta çalışır (sahte `git` betiği gibi sh gerektiren testler için).</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            Skip = "Yalnızca Linux'ta çalışır (sh betiği gerektirir).";
        }
    }
}

public static class RabbitMqTestSupport
{
    public static string Host => Environment.GetEnvironmentVariable("QODRION_TEST_RABBITMQ_HOST") ?? string.Empty;

    public static int Port =>
        int.TryParse(Environment.GetEnvironmentVariable("QODRION_TEST_RABBITMQ_PORT"), out var port) ? port : 5672;

    public static string Username => Environment.GetEnvironmentVariable("QODRION_TEST_RABBITMQ_USER") ?? "guest";

    public static string Password => Environment.GetEnvironmentVariable("QODRION_TEST_RABBITMQ_PASS") ?? "guest";

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(Host);

    private static ConnectionFactory CreateFactory() => new()
    {
        HostName = Host,
        Port = Port,
        UserName = Username,
        Password = Password,
    };

    /// <summary>Kuyrukları (yoksa) durable olarak bildirir ve içlerini boşaltır.</summary>
    public static async Task PurgeAsync(params string[] queues)
    {
        await using var connection = await CreateFactory().CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        foreach (var queue in queues)
        {
            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
            await channel.QueuePurgeAsync(queue);
        }
    }

    public static Task PublishJsonAsync(string queue, object message) =>
        PublishRawAsync(queue, JsonSerializer.Serialize(message));

    public static async Task PublishRawAsync(string queue, string body)
    {
        await using var connection = await CreateFactory().CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        await channel.BasicPublishAsync(string.Empty, queue, Encoding.UTF8.GetBytes(body));
    }

    /// <summary>QODR-0178 — başlıklı yayın (outbox dispatcher'ın yaptığı gibi: x-correlation-id / traceparent).</summary>
    public static async Task PublishWithHeadersAsync(string queue, object message, IDictionary<string, object?> headers)
    {
        await using var connection = await CreateFactory().CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        var props = new BasicProperties { Persistent = true, ContentType = "application/json", Headers = headers };
        await channel.BasicPublishAsync(string.Empty, queue, mandatory: false, props, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message)));
    }

    /// <summary>QODR-0178 — koşulu sağlayan ilk mesajı BAŞLIKLARIYLA döner (başlık değerleri metne çevrilir); zaman aşımında null.</summary>
    public static async Task<(T Message, IReadOnlyDictionary<string, string?> Headers)?> WaitForDeliveryAsync<T>(
        string queue, Func<T, bool> predicate, TimeSpan? timeout = null) where T : class
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        await using var connection = await CreateFactory().CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);

        while (DateTime.UtcNow < deadline)
        {
            var result = await channel.BasicGetAsync(queue, autoAck: true);
            if (result is null)
            {
                await Task.Delay(100);
                continue;
            }

            var message = JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(result.Body.ToArray()));
            if (message is not null && predicate(message))
            {
                var headers = (result.BasicProperties.Headers ?? new Dictionary<string, object?>())
                    .ToDictionary(kv => kv.Key, kv => kv.Value switch { byte[] b => Encoding.UTF8.GetString(b), string t => t, _ => kv.Value?.ToString() });
                return (message, headers);
            }
        }

        return null;
    }

    /// <summary>
    /// Kuyruktan, koşulu sağlayan ilk mesajı döner (diğerlerini tüketip atar);
    /// zaman aşımında null döner.
    /// </summary>
    public static async Task<T?> WaitForMessageAsync<T>(string queue, Func<T, bool> predicate, TimeSpan? timeout = null)
        where T : class
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        await using var connection = await CreateFactory().CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);

        while (DateTime.UtcNow < deadline)
        {
            var result = await channel.BasicGetAsync(queue, autoAck: true);
            if (result is not null)
            {
                var message = JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(result.Body.ToArray()));
                if (message is not null && predicate(message))
                {
                    return message;
                }

                continue;
            }

            await Task.Delay(100);
        }

        return null;
    }

    public static async Task<uint> MessageCountAsync(string queue)
    {
        await using var connection = await CreateFactory().CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        var declared = await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        return declared.MessageCount;
    }

    /// <summary>Koşul sağlanana kadar bekler; zaman aşımında false döner.</summary>
    public static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(100);
        }

        return await condition();
    }
}
