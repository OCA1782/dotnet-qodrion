using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

public class WindowsAgentHeartbeatConsumerTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task HandleMessageAsync_NoExistingRow_CreatesOne()
    {
        await using var db = CreateContext();
        var sentAtUtc = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        await WindowsAgentHeartbeatConsumer.HandleMessageAsync(db, new WindowsAgentHeartbeat(sentAtUtc), CancellationToken.None);

        var status = await db.WindowsAgentStatuses.SingleAsync();
        Assert.Equal(sentAtUtc, status.LastHeartbeatAtUtc);
    }

    [Fact]
    public async Task HandleMessageAsync_ExistingRow_UpdatesInPlace_NeverAddsSecondRow()
    {
        await using var db = CreateContext();
        var first = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var second = new DateTime(2026, 1, 1, 12, 0, 30, DateTimeKind.Utc);

        await WindowsAgentHeartbeatConsumer.HandleMessageAsync(db, new WindowsAgentHeartbeat(first), CancellationToken.None);
        await WindowsAgentHeartbeatConsumer.HandleMessageAsync(db, new WindowsAgentHeartbeat(second), CancellationToken.None);

        var status = await db.WindowsAgentStatuses.SingleAsync();
        Assert.Equal(second, status.LastHeartbeatAtUtc);
    }
}
