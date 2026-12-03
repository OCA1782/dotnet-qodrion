using Qodrion.WindowsAgent.Messaging;

namespace Qodrion.WindowsAgent;

/// <summary>QODR-0160 — Windows Agent DI kayıtları (test edilebilir uzantı metodu; bkz. Worker eşdeğeri).</summary>
public static class WindowsAgentServiceRegistration
{
    public static IServiceCollection AddQodrionWindowsAgent(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.AddHostedService<WindowsAgentWorker>();
        services.AddHostedService<HeartbeatPublisher>();
        return services;
    }
}
