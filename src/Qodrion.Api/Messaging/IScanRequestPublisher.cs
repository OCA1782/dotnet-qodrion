namespace Qodrion.Api.Messaging;

public interface IScanRequestPublisher
{
    /// <summary>
    /// Scan talebini kuyruğa yayınlamayı dener. RabbitMQ erişilemezse
    /// exception fırlatmaz (scan başlatma akışını bloklamaz); yalnızca
    /// loglar. ScanRun bu durumda Queued kalır.
    /// </summary>
    Task PublishAsync(ScanRequested message, CancellationToken cancellationToken = default);
}
