using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Qodrion.Api.Auth;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class UserEndpointsTests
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
    public async Task Admin_CanCreateAndListUsers()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var listResponse = await client.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var users = await listResponse.Content.ReadFromJsonAsync<List<UserResponse>>();
        Assert.Contains(users!, u => u.Username == "reviewer1" && u.Role == "Reviewer");
    }

    [Fact]
    public async Task NonAdmin_CannotAccessUserManagement()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer2", "Str0ngP@ssw0rd!", "Reviewer"));

        var reviewerLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("reviewer2", "Str0ngP@ssw0rd!"));
        var reviewerToken = (await reviewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_GetsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DeactivatedUser_CannotLogin()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer Three", "reviewer3", "Str0ngP@ssw0rd!", "Reviewer"));
        var created = await createResponse.Content.ReadFromJsonAsync<UserResponse>();

        var statusResponse = await client.PatchAsJsonAsync($"/api/users/{created!.Id}/status",
            new UpdateStatusRequest("Inactive"));
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("reviewer3", "Str0ngP@ssw0rd!"));

        Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);
    }
}
