namespace Qodrion.Api.Messaging;

public interface IProjectFingerprintPublisher
{
    /// <summary>
    /// Fingerprint talebini kuyruğa yayınlamayı dener. RabbitMQ erişilemezse
    /// exception fırlatmaz (proje oluşturma akışını bloklamaz); yalnızca
    /// loglar. Fingerprint sonradan manuel/retriggered akışla tamamlanabilir.
    /// </summary>
    Task PublishAsync(ProjectFingerprintRequested message, CancellationToken cancellationToken = default);
}
