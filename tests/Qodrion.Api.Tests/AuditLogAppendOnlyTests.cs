using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class AuditLogAppendOnlyTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task Modifying_AnExistingAuditLog_Throws()
    {
        await using var db = CreateContext();
        var entry = new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Action = "ProjectCreated",
            EntityType = "Project",
            EntityId = Guid.NewGuid().ToString(),
        };
        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync();

        entry.Action = "Tampered";

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Deleting_AnExistingAuditLog_Throws()
    {
        await using var db = CreateContext();
        var entry = new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Action = "ProjectCreated",
            EntityType = "Project",
            EntityId = Guid.NewGuid().ToString(),
        };
        db.AuditLogs.Add(entry);
        await db.SaveChangesAsync();

        db.AuditLogs.Remove(entry);

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
