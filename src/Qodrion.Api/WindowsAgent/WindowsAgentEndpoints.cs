using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;

namespace Qodrion.Api.WindowsAgent;

public static class WindowsAgentEndpoints
{
    /// <summary>30sn heartbeat aralığının ~4 katı — ağ gecikmesine/tek bir kaçırılan heartbeat'e tolerans.</summary>
    private static readonly TimeSpan ConnectedThreshold = TimeSpan.FromMinutes(2);

    public static void MapWindowsAgentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/windows-agent/status", async (QodrionDbContext db) =>
        {
            var status = await db.WindowsAgentStatuses.FirstOrDefaultAsync();
            var connected = status is not null && DateTime.UtcNow - status.LastHeartbeatAtUtc <= ConnectedThreshold;

            return Results.Ok(new WindowsAgentStatusResponse(connected, status?.LastHeartbeatAtUtc));
        }).RequireAuthorization(Policies.AdminOnly);
    }
}
