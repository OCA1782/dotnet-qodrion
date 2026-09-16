using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Users;
using Qodrion.Api.WindowsAgent;
using Xunit;

namespace Qodrion.Api.Tests;

public class WindowsAgentStatusEndpointsTests
{
    private static async Task<(HttpClient client, string adminToken)> CreateClientWithAdminAsync(CustomWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();

        return (client, login!.Token);
    }

    [Fact]
    public async Task GetStatus_NoHeartbeatEver_ReturnsNotConnectedWithNullTimestamp()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync("/api/windows-agent/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = await response.Content.ReadFromJsonAsync<WindowsAgentStatusResponse>();
        Assert.False(status!.Connected);
        Assert.Null(status.LastHeartbeatAtUtc);
    }

    [Fact]
    public async Task GetStatus_RecentHeartbeat_ReturnsConnected()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.WindowsAgentStatuses.Add(new WindowsAgentStatus { Id = Guid.NewGuid(), LastHeartbeatAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/windows-agent/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = await response.Content.ReadFromJsonAsync<WindowsAgentStatusResponse>();
        Assert.True(status!.Connected);
        Assert.NotNull(status.LastHeartbeatAtUtc);
    }

    [Fact]
    public async Task GetStatus_StaleHeartbeat_ReturnsNotConnected()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.WindowsAgentStatuses.Add(new WindowsAgentStatus
            {
                Id = Guid.NewGuid(),
                LastHeartbeatAtUtc = DateTime.UtcNow.AddMinutes(-10),
            });
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/windows-agent/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var status = await response.Content.ReadFromJsonAsync<WindowsAgentStatusResponse>();
        Assert.False(status!.Connected);
        Assert.NotNull(status.LastHeartbeatAtUtc);
    }

    [Fact]
    public async Task GetStatus_NonAdmin_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Viewer One", "viewer1", "Str0ngP@ssw0rd!", "Viewer"));
        var viewerLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("viewer1", "Str0ngP@ssw0rd!"));
        var viewerToken = (await viewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        var response = await client.GetAsync("/api/windows-agent/status");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
