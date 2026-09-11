using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class AuditLogTests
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
    public async Task UserCreation_WritesAuditLogEntry()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));

        var logsResponse = await client.GetAsync("/api/audit-logs");
        Assert.Equal(HttpStatusCode.OK, logsResponse.StatusCode);

        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(logs!, l => l.Action == "UserCreated" && l.EntityType == "User");
        // first-admin-setup de kendi UserCreated event'ini yazar (actorId=null)
        Assert.Equal(2, logs!.Count(l => l.Action == "UserCreated"));
    }

    [Fact]
    public async Task Reviewer_CannotAccessAuditLogs()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        var reviewerLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("reviewer1", "Str0ngP@ssw0rd!"));
        var reviewerToken = (await reviewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var response = await client.GetAsync("/api/audit-logs");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RoleChange_WritesAuditLogEntry_WithActorId()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        var created = await createResponse.Content.ReadFromJsonAsync<UserResponse>();

        await client.PatchAsJsonAsync($"/api/users/{created!.Id}/role", new UpdateRoleRequest("Approver"));

        var logsResponse = await client.GetAsync("/api/audit-logs?action=UserRoleChanged");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();

        var entry = Assert.Single(logs!);
        Assert.Equal("UserRoleChanged", entry.Action);
        Assert.NotNull(entry.ActorId);
    }
}
