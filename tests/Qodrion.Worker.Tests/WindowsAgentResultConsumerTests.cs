using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Worker.Messaging;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0057 — `WindowsAgentResultConsumer.HandleMessage`'ın RabbitMQ/DI'dan
/// bağımsız çalıştığını doğrular. Worker'ın DB erişimi olmadığından
/// (QODR-0008 sınırı), bu MVP/smoke-test kapsamında sonuç yalnızca
/// loglanır (bkz. sınıf üstündeki kapsam notu) — burada exception
/// atılmadan çalıştığı doğrulanır.
/// </summary>
public class WindowsAgentResultConsumerTests
{
    [Fact]
    public void HandleMessage_SucceededResult_DoesNotThrow()
    {
        var message = new WindowsAgentBuildCompleted(Guid.NewGuid(), "Succeeded", 0, null);
        var exception = Record.Exception(() => WindowsAgentResultConsumer.HandleMessage(NullLogger.Instance, message));
        Assert.Null(exception);
    }

    [Fact]
    public void HandleMessage_FailedResult_DoesNotThrow()
    {
        var message = new WindowsAgentBuildCompleted(Guid.NewGuid(), "Failed", 3, "File.cs(10,5): error CS1002: ; expected");
        var exception = Record.Exception(() => WindowsAgentResultConsumer.HandleMessage(NullLogger.Instance, message));
        Assert.Null(exception);
    }
}
