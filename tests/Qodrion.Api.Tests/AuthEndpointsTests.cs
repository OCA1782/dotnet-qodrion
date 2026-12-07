using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Qodrion.Api.Auth;
using Qodrion.Api.Users;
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
    public async Task Login_ForInactiveUser_ReturnsUnauthorized()
    {
        // QODR-0125 — AuthEndpoints.cs'in `user.Status != Active` kontrolü
        // zaten doğruydu ama hiç test edilmemişti.
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
        var adminLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var adminToken = (await adminLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Inactive User", "inactive-user", "Str0ngP@ssw0rd!", "Viewer"));
        var created = await createResponse.Content.ReadFromJsonAsync<UserResponse>();

        var statusResponse = await client.PatchAsJsonAsync($"/api/users/{created!.Id}/status", new UpdateStatusRequest("Inactive"));
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("inactive-user", "Str0ngP@ssw0rd!"));

        Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);
    }

    [Fact]
    public async Task Login_ExceedingRateLimit_ReturnsTooManyRequests()
    {
        // QODR-0128 — `/api/auth/login`e IP-bazlı bir fixed-window rate
        // limiter (1 dakikada 5 deneme) eklendi.
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        HttpResponseMessage? lastResponse = null;
        for (var i = 0; i < 6; i++)
        {
            lastResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "WrongPassword!"));
        }

        Assert.Equal((HttpStatusCode)429, lastResponse!.StatusCode);
    }

    [Fact]
    public async Task Login_WithinRateLimit_StillWorksNormally()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        for (var i = 0; i < 3; i++)
        {
            var failedAttempt = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "WrongPassword!"));
            Assert.Equal(HttpStatusCode.Unauthorized, failedAttempt.StatusCode);
        }

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithRememberMe_IssuesLongerLivedTokenThanDefault()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        var defaultLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var defaultToken = (await defaultLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        var rememberedLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "Str0ngP@ssw0rd!", RememberMe: true));
        var rememberedToken = (await rememberedLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        var handler = new JwtSecurityTokenHandler();
        var defaultExpiry = handler.ReadJwtToken(defaultToken).ValidTo;
        var rememberedExpiry = handler.ReadJwtToken(rememberedToken).ValidTo;

        Assert.True(rememberedExpiry - defaultExpiry > TimeSpan.FromDays(1));
    }

    [Fact]
    public async Task Refresh_WithValidToken_ReturnsNewWorkingToken_AndRememberMeIsLonger()
    {
        // QODR-0181 — oturum uzatma
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!")))
            .Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", login!.Token);

        var normal = await (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest()))
            .Content.ReadFromJsonAsync<LoginResponse>();
        var remembered = await (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(true)))
            .Content.ReadFromJsonAsync<LoginResponse>();

        Assert.Equal("admin", normal!.Username);
        var handler = new JwtSecurityTokenHandler();
        Assert.True(handler.ReadJwtToken(remembered!.Token).ValidTo - handler.ReadJwtToken(normal.Token).ValidTo > TimeSpan.FromDays(1));

        client.DefaultRequestHeaders.Authorization = new("Bearer", normal.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Refresh_WithoutToken_ReturnsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest());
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

    [Fact]
    public async Task CreateTenant_SucceedsRepeatedly_UnlikeFirstAdminSetup()
    {
        // QODR-0095 — POST /api/tenants has no "already done" gate, unlike
        // /api/setup/first-admin (which only ever succeeds once, globally).
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        var firstTenantResponse = await client.PostAsJsonAsync("/api/tenants",
            new FirstAdminSetupRequest("Acme Inc", "Acme Admin", "acme-admin", "Str0ngP@ssw0rd!"));
        Assert.Equal(HttpStatusCode.Created, firstTenantResponse.StatusCode);

        var secondTenantResponse = await client.PostAsJsonAsync("/api/tenants",
            new FirstAdminSetupRequest("Globex Corp", "Globex Admin", "globex-admin", "Str0ngP@ssw0rd!"));
        Assert.Equal(HttpStatusCode.Created, secondTenantResponse.StatusCode);

        var firstTenant = await firstTenantResponse.Content.ReadFromJsonAsync<MeResponse>();
        var secondTenant = await secondTenantResponse.Content.ReadFromJsonAsync<MeResponse>();
        Assert.NotEqual(firstTenant!.TenantId, secondTenant!.TenantId);
    }

    [Fact]
    public async Task CreateTenant_NewAdminCanLogin_AndJwtCarriesTheNewTenantId()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/tenants",
            new FirstAdminSetupRequest("Acme Inc", "Acme Admin", "acme-admin-2", "Str0ngP@ssw0rd!"));
        var created = await createResponse.Content.ReadFromJsonAsync<MeResponse>();

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("acme-admin-2", "Str0ngP@ssw0rd!"));
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();

        client.DefaultRequestHeaders.Authorization = new("Bearer", login!.Token);
        var meResponse = await client.GetAsync("/api/me");
        var me = await meResponse.Content.ReadFromJsonAsync<MeResponse>();

        Assert.Equal(created!.TenantId, me!.TenantId);
    }

    [Fact]
    public async Task CreateTenant_WithAlreadyUsedUsername_ReturnsConflict()
    {
        // Username is globally unique (not per-tenant) -- proven directly here.
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        var response = await client.PostAsJsonAsync("/api/tenants",
            new FirstAdminSetupRequest("Someone Else's Org", "Someone Else", "admin", "Str0ngP@ssw0rd!"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
