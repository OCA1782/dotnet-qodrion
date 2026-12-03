using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Qodrion.Api.Data;
using Qodrion.Api.Messaging;
using RabbitMQ.Client;

namespace Qodrion.Api.Health;

/// <summary>QODR-0162 — veritabanı erişilebilir değilse API hazır DEĞİLDİR (Unhealthy → 503).</summary>
public sealed class DatabaseHealthCheck(QodrionDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("Veritabanına bağlanılamadı.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Veritabanı kontrolü başarısız.", ex);
        }
    }
}

/// <summary>
/// Broker erişilemezse API hâlâ istek kabul eder (mesajlar outbox'ta bekler), bu yüzden Unhealthy değil
/// <c>Degraded</c> döner: hazır kalır ama durum görünür olur.
/// </summary>
public sealed class RabbitMqHealthCheck(IOptions<RabbitMqOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var o = options.Value;
            var factory = new ConnectionFactory { HostName = o.Host, Port = o.Port, UserName = o.Username, Password = o.Password };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await using var connection = await factory.CreateConnectionAsync(timeout.Token);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Degraded("RabbitMQ erişilemiyor; mesajlar outbox'ta bekliyor.", ex);
        }
    }
}

/// <summary>Vazgeçilmiş outbox satırı veya uzun süredir bekleyen mesaj varsa <c>Degraded</c>.</summary>
public sealed class OutboxHealthCheck(QodrionDbContext db, TimeProvider? timeProvider = null) : IHealthCheck
{
    public static readonly TimeSpan MaxPendingAge = TimeSpan.FromMinutes(5);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var abandoned = await db.OutboxMessages.CountAsync(m => m.AbandonedAtUtc != null, cancellationToken);
            var cutoff = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime - MaxPendingAge;
            var stale = await db.OutboxMessages.CountAsync(m => m.AbandonedAtUtc == null && m.CreatedAtUtc < cutoff, cancellationToken);
            return abandoned > 0 || stale > 0
                ? HealthCheckResult.Degraded($"Outbox: {abandoned} vazgeçilmiş, {stale} uzun süredir bekleyen mesaj var.")
                : HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Outbox kontrolü başarısız.", ex);
        }
    }
}
