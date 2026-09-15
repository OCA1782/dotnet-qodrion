namespace Qodrion.Worker.Messaging;

public interface IWindowsAgentBuildPublisher
{
    /// <summary>
    /// Windows Agent build talebini kuyruğa yayınlamayı dener.
    /// RabbitMQ erişilemezse veya hiçbir Agent bağlı değilse exception
    /// fırlatmaz (best-effort, "varsa denenir" ilkesi) — ana scan akışını
    /// hiçbir şekilde bloklamaz/etkilemez.
    /// </summary>
    Task PublishAsync(WindowsAgentBuildRequested message, CancellationToken cancellationToken = default);
}
