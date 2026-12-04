using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Messaging;

/// <summary>
/// QODR-0160 — üç API yayıncı arayüzünün (scan, fingerprint, dry-run) TEK
/// gerçeklemesi. Mesajı doğrudan broker'a göndermek yerine isteğin kendi
/// <see cref="QodrionDbContext"/>'ine outbox satırı olarak yazar; teslimi
/// <see cref="OutboxDispatcher"/> üstlenir. Böylece RabbitMQ o an
/// erişilemese de mesaj kaybolmaz (eski "fire-and-forget" davranışı kalktı).
/// </summary>
public class OutboxPublisher(QodrionDbContext db, IDataProtectionProvider dataProtection, OutboxSignal signal, TimeProvider? timeProvider = null,
    IHttpContextAccessor? httpContextAccessor = null)
    : IScanRequestPublisher, IProjectFingerprintPublisher, IRemediationDryRunPublisher
{
    public const string ProtectorPurpose = "Qodrion.Outbox.v1";

    public Task PublishAsync(ScanRequested message, CancellationToken cancellationToken = default)
        => EnqueueAsync(RabbitMqOptions.ScanRequestedQueue, message, cancellationToken);

    public Task PublishAsync(ProjectFingerprintRequested message, CancellationToken cancellationToken = default)
        => EnqueueAsync(RabbitMqOptions.ProjectFingerprintQueue, message, cancellationToken);

    public Task PublishAsync(RemediationDryRunRequested message, CancellationToken cancellationToken = default)
        => EnqueueAsync(RabbitMqOptions.RemediationDryRunRequestedQueue, message, cancellationToken);

    private async Task EnqueueAsync<T>(string queue, T message, CancellationToken cancellationToken)
    {
        var protector = dataProtection.CreateProtector(ProtectorPurpose);
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Queue = queue,
            ProtectedPayload = protector.Protect(JsonSerializer.Serialize(message)),
            CreatedAtUtc = now,
            NextAttemptAtUtc = now,
            CorrelationId = httpContextAccessor is null ? null : Observability.CorrelationId.Current(httpContextAccessor),
        });
        await db.SaveChangesAsync(cancellationToken);
        signal.Notify();
    }
}

/// <summary>Yeni outbox satırı eklenince dispatcher'ı bekleme süresini kısaltarak uyandırır.</summary>
public class OutboxSignal
{
    private readonly SemaphoreSlim _semaphore = new(0, int.MaxValue);

    public void Notify() => _semaphore.Release();

    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(timeout, cancellationToken);
        // Birikmiş sinyalleri tek turda tüket.
        while (_semaphore.CurrentCount > 0 && await _semaphore.WaitAsync(0, cancellationToken))
        {
        }
    }
}
