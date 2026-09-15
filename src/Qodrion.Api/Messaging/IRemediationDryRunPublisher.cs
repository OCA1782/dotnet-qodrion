namespace Qodrion.Api.Messaging;

public interface IRemediationDryRunPublisher
{
    /// <summary>
    /// Dry-run talebini kuyruğa yayınlamayı dener. RabbitMQ erişilemezse
    /// exception fırlatmaz (tetikleme akışını bloklamaz); yalnızca loglar.
    /// PatchRun bu durumda Queued kalır.
    /// </summary>
    Task PublishAsync(RemediationDryRunRequested message, CancellationToken cancellationToken = default);
}
