using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Qodrion.Messaging;

/// <summary>
/// QODR-0161 — tüketici hata politikası (Api, Worker ve Windows Agent tarafından ortak kullanılır;
/// her projeye kaynak olarak bağlanır). Eskiden işlenemeyen mesaj <c>Nack(requeue:false)</c> ile
/// SESSİZCE düşürülüyordu. Şimdi:
///   • Kalıcı hata (bozuk JSON): doğrudan <c>&lt;kuyruk&gt;.dead</c> kuyruğuna taşınır.
///   • Geçici hata: <see cref="MaxAttempts"/> denemeye kadar kaynak kuyruğa yeniden yayınlanır
///     (<c>x-attempt</c> başlığı), sonra dead-letter'a taşınır.
/// Orijinal mesaj her durumda ack'lenir; mesaj ya yeniden kuyruğa ya da dead kuyruğuna GİTMİŞTİR,
/// yani kaybolmaz. Dead kuyruğu mevcut kuyrukların argümanlarını değiştirmez (DLX gerektirmez),
/// dolayısıyla yayında olan kuyruklarla uyumludur.
/// </summary>
public static class DeadLetter
{
    public const int MaxAttempts = 3;
    public const string AttemptHeader = "x-attempt";

    private static readonly Meter Meter = new("Qodrion.Messaging");
    private static readonly Counter<long> Retried = Meter.CreateCounter<long>("qodrion.messaging.retried", description: "Yeniden kuyruğa alınan işlenemeyen mesajlar");
    private static readonly Counter<long> DeadLettered = Meter.CreateCounter<long>("qodrion.messaging.dead_lettered", description: "Dead-letter kuyruğuna taşınan mesajlar");

    private static void CopyCorrelation(IReadOnlyBasicProperties? source, Dictionary<string, object?> target)
    {
        var id = Correlation.Read(source);
        if (id is not null)
        {
            target[Correlation.HeaderName] = id;
        }
    }

    public static string QueueFor(string queue) => queue + ".dead";

    public static async Task HandleFailureAsync(
        IChannel channel, string queue, BasicDeliverEventArgs ea, Exception exception, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            var attempt = ReadAttempt(ea.BasicProperties?.Headers);
            var permanent = exception is JsonException;

            if (!permanent && attempt + 1 < MaxAttempts)
            {
                var retryHeaders = new Dictionary<string, object?> { [AttemptHeader] = attempt + 1 };
                CopyCorrelation(ea.BasicProperties, retryHeaders);
                var retryProps = new BasicProperties { Persistent = true, ContentType = ea.BasicProperties?.ContentType, Headers = retryHeaders };
                await channel.BasicPublishAsync(string.Empty, queue, mandatory: false, retryProps, ea.Body, cancellationToken);
                Retried.Add(1, new KeyValuePair<string, object?>("queue", queue));
                logger.LogWarning("Mesaj yeniden kuyruğa alındı (Queue={Queue}, Attempt={Attempt}/{Max}).", queue, attempt + 1, MaxAttempts);
            }
            else
            {
                var dead = QueueFor(queue);
                await channel.QueueDeclareAsync(dead, durable: true, exclusive: false, autoDelete: false, cancellationToken: cancellationToken);
                var deadHeaders = new Dictionary<string, object?>
                {
                    [AttemptHeader] = attempt + 1,
                    ["x-source-queue"] = queue,
                    ["x-error"] = Truncate(exception.GetType().Name + ": " + exception.Message, 500),
                    ["x-failed-at"] = DateTime.UtcNow.ToString("O"),
                };
                CopyCorrelation(ea.BasicProperties, deadHeaders);
                var deadProps = new BasicProperties { Persistent = true, ContentType = ea.BasicProperties?.ContentType, Headers = deadHeaders };
                await channel.BasicPublishAsync(string.Empty, dead, mandatory: false, deadProps, ea.Body, cancellationToken);
                DeadLettered.Add(1, new KeyValuePair<string, object?>("queue", queue), new KeyValuePair<string, object?>("permanent", permanent));
                logger.LogError("Mesaj dead-letter kuyruğuna taşındı (Queue={Dead}, Permanent={Permanent}).", dead, permanent);
            }

            await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Yeniden yayın/dead-letter başarısız (ör. bağlantı koptu): ack GÖNDERİLMEZ; kanal kapanınca
            // broker mesajı yeniden teslim eder — kayıp yok.
            logger.LogError(ex, "Hatalı mesaj için dead-letter işlemi başarısız; mesaj yeniden teslim edilecek (Queue={Queue}).", queue);
        }
    }

    public static int ReadAttempt(IDictionary<string, object?>? headers)
    {
        if (headers is null || !headers.TryGetValue(AttemptHeader, out var value) || value is null)
        {
            return 0;
        }

        return value switch
        {
            int i => i,
            long l => (int)l,
            byte[] bytes when int.TryParse(Encoding.UTF8.GetString(bytes), out var parsed) => parsed,
            _ => 0,
        };
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
