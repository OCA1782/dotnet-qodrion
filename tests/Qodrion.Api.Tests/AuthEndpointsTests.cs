using System.Net;
using System.Net.Http.Json;
using Qodrion.Api.Auth;
using Xunit;

namespace Qodrion.Api.Tests;

public class AuthEndpointsTests
{
    [Fact]
    public async Task FirstAdminSetup_ThenLogin_ThenMe_Succeeds()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var statusBefore = await client.GetFromJsonAsync<SetupStatusResponse>("/api/auth/status");
        Assert.True(statusBefore!.SetupRequired);

        var setupResponse = await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
        Assert.Equal(HttpStatusCode.Created, setupResponse.StatusCode);

        var statusAfter = await client.GetFromJsonAsync<SetupStatusResponse>("/api/auth/status");
        Assert.False(statusAfter!.SetupRequired);

        var secondSetup = await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Other", "Other", "other", "Str0ngP@ssw0rd!"));
        Assert.Equal(HttpStatusCode.Conflict, secondSetup.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.False(string.IsNullOrWhiteSpace(login!.Token));
        Assert.Equal("Admin", login.Role);

        client.DefaultRequestHeaders.Authorization = new("Bearer", login.Token);
        var meResponse = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, meResponse.StatusCode);
        var me = await meResponse.Content.ReadFromJsonAsync<MeResponse>();
        Assert.Equal("admin", me!.Username);
        Assert.Equal("Admin", me.Role);
    }

    [Fact]
    public async Task Login_WithWrongPassword_ReturnsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        var response = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "WrongPassword!"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_WithoutToken_ReturnsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
