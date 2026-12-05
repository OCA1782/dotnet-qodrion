using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Observability;

namespace Qodrion.Api.Messaging;

public class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>false: dispatcher çalışmaz (yalnızca test/özel senaryo).</summary>
    public bool Enabled { get; set; } = true;

    public int PollSeconds { get; set; } = 2;
    public int BatchSize { get; set; } = 50;

    /// <summary>Bu kadar başarısız denemeden sonra mesajdan vazgeçilir (payload silinir).</summary>
    public int MaxAttempts { get; set; } = 20;

    public int MaxBackoffSeconds { get; set; } = 60;

    /// <summary>Talep edilen satırın başka dispatcher'a görünmeyeceği süre (kopyalar arası çakışmayı önler).</summary>
    public int LeaseSeconds { get; set; } = 120;
}

/// <summary>
/// QODR-0160 — outbox satırlarını RabbitMQ'ya teslim eder: kalıcı (persistent)
/// mesaj + publisher confirm; başarıda satır silinir, hatada üstel geri çekilmeyle
/// yeniden denenir. Teslim "en az bir kez"dir (confirm sonrası silme öncesi
/// çökme nadiren çift mesaj üretebilir; tüketiciler ScanRun/PatchRun durumuna
/// göre idempotenttir).
/// </summary>
public class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> rabbitOptions,
    IOptions<OutboxOptions> outboxOptions,
    OutboxSignal signal,
    ILogger<OutboxDispatcher> logger,
    TimeProvider? timeProvider = null) : BackgroundService
{
    /// <summary>QODR-0164 — saat enjekte edilebilir (testlerde FakeTimeProvider); varsayılan sistem saati.</summary>
    private DateTime Now => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    private readonly RabbitMqOptions _rabbit = rabbitOptions.Value;
    private readonly OutboxOptions _options = outboxOptions.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var protector = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(OutboxPublisher.ProtectorPurpose);
                await DispatchPendingAsync(db, protector, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox dispatch turu başarısız.");
            }

            try
            {
                await signal.WaitAsync(TimeSpan.FromSeconds(_options.PollSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Vadesi gelen satırları teslim eder; teslim edilen satır sayısını döndürür.</summary>
    public async Task<int> DispatchPendingAsync(QodrionDbContext db, IDataProtector protector, CancellationToken cancellationToken)
    {
        QodrionMetrics.Touch();
        QodrionMetrics.SetPendingOutbox(await db.OutboxMessages.LongCountAsync(m => m.AbandonedAtUtc == null, cancellationToken));
        var due = await ClaimDueAsync(db, cancellationToken);
        if (due.Count == 0)
        {
            return 0;
        }

        IConnection? connection = null;
        IChannel? channel = null;
        var delivered = 0;
        try
        {
            foreach (var message in due)
            {
                try
                {
                    if (channel is null)
                    {
                        var factory = new ConnectionFactory
                        {
                            HostName = _rabbit.Host,
                            Port = _rabbit.Port,
                            UserName = _rabbit.Username,
                            Password = _rabbit.Password,
                        };
                        connection = await factory.CreateConnectionAsync(cancellationToken);
                        channel = await connection.CreateChannelAsync(
                            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
                            cancellationToken);
                    }

                    await channel.QueueDeclareAsync(message.Queue, durable: true, exclusive: false, autoDelete: false,
                        cancellationToken: cancellationToken);
                    var body = Encoding.UTF8.GetBytes(protector.Unprotect(message.ProtectedPayload!));
                    // QODR-0178 — yayın bir span'dır (kimlikle etiketli); traceparent başlığı Worker'ın tüketici span'ını buna bağlar.
                    using var publishActivity = QodrionMetrics.Source.StartActivity("outbox.publish", System.Diagnostics.ActivityKind.Producer);
                    publishActivity?.SetTag(Qodrion.Messaging.Correlation.CorrelationTag, message.CorrelationId);
                    publishActivity?.SetTag("messaging.destination.name", message.Queue);
                    await channel.BasicPublishAsync(
                        exchange: string.Empty,
                        routingKey: message.Queue,
                        mandatory: false,
                        basicProperties: Qodrion.Messaging.Correlation.PublishProperties(message.CorrelationId),
                        body: body,
                        cancellationToken: cancellationToken);

                    db.OutboxMessages.Remove(message);
                    await db.SaveChangesAsync(cancellationToken);
                    delivered++;
                    QodrionMetrics.OutboxDelivered.Add(1, new KeyValuePair<string, object?>("queue", message.Queue));
                    QodrionMetrics.OutboxDeliveryDelaySeconds.Record(Math.Max(0, (Now - message.CreatedAtUtc).TotalSeconds));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    await RecordFailureAsync(db, message, ex, cancellationToken);
                    // Bağlantı hatası sonrası kanalı sıfırla; bir sonraki satır yeniden bağlansın.
                    await DisposeQuietlyAsync(channel, connection);
                    channel = null;
                    connection = null;
                }
            }
        }
        finally
        {
            await DisposeQuietlyAsync(channel, connection);
        }

        return delivered;
    }

    /// <summary>
    /// QODR-0161 — vadesi gelen satırları TALEP eder. PostgreSQL'de tek atomik
    /// <c>UPDATE … WHERE Id IN (SELECT … FOR UPDATE SKIP LOCKED) RETURNING *</c> ile satırlar bir "kira"
    /// süresiyle (NextAttemptAtUtc ileri alınır) alınır; böylece birden fazla API kopyası (veya aynı
    /// anda iki tur) aynı satırı ASLA birlikte göndermez. Çöken bir dispatcher'ın satırları kira
    /// bitince başkası tarafından alınır. İlişkisel olmayan sağlayıcıda (testlerde InMemory) düz sorgu.
    /// </summary>
    public async Task<List<OutboxMessage>> ClaimDueAsync(QodrionDbContext db, CancellationToken cancellationToken)
    {
        var now = Now;
        if (!db.Database.IsRelational())
        {
            return await db.OutboxMessages
                .Where(m => m.AbandonedAtUtc == null && m.NextAttemptAtUtc <= now)
                .OrderBy(m => m.CreatedAtUtc)
                .Take(_options.BatchSize)
                .ToListAsync(cancellationToken);
        }

        var leaseUntil = now.AddSeconds(_options.LeaseSeconds);
        return await db.OutboxMessages
            .FromSqlInterpolated($"""
                UPDATE "OutboxMessages" SET "NextAttemptAtUtc" = {leaseUntil}
                WHERE "Id" IN (
                    SELECT "Id" FROM "OutboxMessages"
                    WHERE "AbandonedAtUtc" IS NULL AND "NextAttemptAtUtc" <= {now}
                    ORDER BY "CreatedAtUtc" LIMIT {_options.BatchSize}
                    FOR UPDATE SKIP LOCKED)
                RETURNING *
                """)
            .ToListAsync(cancellationToken);
    }

    private async Task RecordFailureAsync(QodrionDbContext db, OutboxMessage message, Exception ex, CancellationToken cancellationToken)
    {
        message.Attempts++;
        QodrionMetrics.OutboxFailed.Add(1, new KeyValuePair<string, object?>("queue", message.Queue));
        message.LastError = ex.GetType().Name + ": " + ex.Message;
        if (message.Attempts >= _options.MaxAttempts)
        {
            message.AbandonedAtUtc = Now;
            QodrionMetrics.OutboxAbandoned.Add(1, new KeyValuePair<string, object?>("queue", message.Queue));
            message.ProtectedPayload = null; // token vb. içeren payload'u saklamaya devam etme
            logger.LogError(ex, "Outbox mesajından vazgeçildi (Id={OutboxId}, Queue={Queue}, Attempts={Attempts}).",
                message.Id, message.Queue, message.Attempts);
        }
        else
        {
            var backoff = Math.Min(Math.Pow(2, message.Attempts), _options.MaxBackoffSeconds);
            message.NextAttemptAtUtc = Now.AddSeconds(backoff);
            logger.LogWarning(ex, "Outbox mesajı teslim edilemedi, {Backoff:0}s sonra yeniden denenecek (Id={OutboxId}, Queue={Queue}, Attempts={Attempts}).",
                backoff, message.Id, message.Queue, message.Attempts);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task DisposeQuietlyAsync(IChannel? channel, IConnection? connection)
    {
        try
        {
            if (channel is not null) await channel.DisposeAsync();
            if (connection is not null) await connection.DisposeAsync();
        }
        catch
        {
            // Zaten kopmuş bağlantının kapatma hatası önemsiz.
        }
    }
}
