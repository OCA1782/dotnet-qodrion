using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Qodrion.Api.Auth;
using Qodrion.Api.Risk;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class GateThresholdEndpointsTests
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

    private static async Task<string> CreateUserAndLoginAsync(HttpClient client, string adminToken, string username, string role)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await client.PostAsJsonAsync("/api/users", new CreateUserRequest(username, username, "Str0ngP@ssw0rd!", role));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        return login!.Token;
    }

    [Fact]
    public async Task GetThresholds_ForFreshTenant_ReturnsSeededDefaults()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync("/api/risk/gate-thresholds");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<GateThresholdResponse>();
        Assert.Equal(GateEvaluator.DefaultWarnThreshold, body!.WarnThreshold);
        Assert.Equal(GateEvaluator.DefaultBlockThreshold, body.BlockThreshold);
    }

    [Fact]
    public async Task Admin_CanUpdateThresholds_AndChangeIsAudited()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PatchAsJsonAsync("/api/risk/gate-thresholds", new UpdateGateThresholdRequest(10, 20));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<GateThresholdResponse>();
        Assert.Equal(10, body!.WarnThreshold);
        Assert.Equal(20, body.BlockThreshold);
        Assert.NotNull(body.UpdatedAtUtc);
        Assert.NotNull(body.UpdatedByUserId);

        var getResponse = await client.GetAsync("/api/risk/gate-thresholds");
        var getBody = await getResponse.Content.ReadFromJsonAsync<GateThresholdResponse>();
        Assert.Equal(10, getBody!.WarnThreshold);
        Assert.Equal(20, getBody.BlockThreshold);
    }

    [Theory]
    [InlineData(50, 40)]
    [InlineData(40, 40)]
    [InlineData(-1, 50)]
    [InlineData(50, 101)]
    public async Task Admin_UpdateWithInvalidThresholds_ReturnsBadRequest(int warn, int block)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PatchAsJsonAsync("/api/risk/gate-thresholds", new UpdateGateThresholdRequest(warn, block));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Reviewer_CanReadThresholds_ButCannotUpdate()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var getResponse = await client.GetAsync("/api/risk/gate-thresholds");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);

        var patchResponse = await client.PatchAsJsonAsync("/api/risk/gate-thresholds", new UpdateGateThresholdRequest(10, 20));
        Assert.Equal(HttpStatusCode.Forbidden, patchResponse.StatusCode);
    }

    [Fact]
    public async Task GetThresholds_WithoutToken_ReturnsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/risk/gate-thresholds");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
