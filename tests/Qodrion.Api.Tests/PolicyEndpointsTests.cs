using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Qodrion.Api.Auth;
using Qodrion.Api.Audit;
using Qodrion.Api.PolicyLite;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class PolicyEndpointsTests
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
    public async Task Admin_CanViewActivePolicy_WithAllRulesEnabled()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync("/api/policies/active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var policy = await response.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.Equal(PolicyPackSeeder.BuiltInPackName, policy!.Name);
        Assert.Equal(BuiltInRuleCatalog.All.Count, policy.Rules.Count);
        Assert.All(policy.Rules, r => Assert.True(r.IsEnabled));
        Assert.Contains(policy.Rules, r => r.RuleId == "QD-DOTNET-SEC-001" && r.Category == "Security");
    }

    [Fact]
    public async Task Admin_CanDisableRule_WithReason_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(false, "Too many false positives in this environment."));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<PolicyRuleResponse>();
        Assert.False(updated!.IsEnabled);
        Assert.Equal("Too many false positives in this environment.", updated.DisabledReason);
        Assert.NotNull(updated.DisabledAtUtc);

        var logsResponse = await client.GetAsync("/api/audit-logs?action=PolicyRuleDisabled");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(logs!, l => l.EntityId == updated.Id.ToString());
    }

    [Fact]
    public async Task DisableRule_WithoutReason_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(false, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Admin_CanReEnableRule_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(false, "Temporary"));

        var response = await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(true, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<PolicyRuleResponse>();
        Assert.True(updated!.IsEnabled);
        Assert.Null(updated.DisabledReason);
        Assert.Null(updated.DisabledAtUtc);

        var logsResponse = await client.GetAsync("/api/audit-logs?action=PolicyRuleEnabled");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Single(logs!);
    }

    [Fact]
    public async Task ToggleUnknownRule_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PatchAsJsonAsync("/api/policies/rules/QD-DOES-NOT-EXIST",
            new UpdatePolicyRuleRequest(true, null));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Viewer_CannotViewOrToggle_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var token = await CreateUserAndLoginAsync(client, adminToken, "viewer1", "Viewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var viewResponse = await client.GetAsync("/api/policies/active");
        Assert.Equal(HttpStatusCode.Forbidden, viewResponse.StatusCode);

        var toggleResponse = await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(false, "Reason"));
        Assert.Equal(HttpStatusCode.Forbidden, toggleResponse.StatusCode);
    }

    [Theory]
    [InlineData("Reviewer")]
    [InlineData("Approver")]
    public async Task ReviewerAndApprover_CanViewActivePolicy_ButCannotToggle_ReturnsForbidden(string role)
    {
        // QODR-0076 — GET /api/policies/active was relaxed to AdminOrReviewerOrApprover so
        // a Reviewer/Approver has the context needed to propose/review a change-request;
        // the mutating PATCH endpoint remains Admin-only.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var token = await CreateUserAndLoginAsync(client, adminToken, role.ToLowerInvariant() + "1", role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var viewResponse = await client.GetAsync("/api/policies/active");
        Assert.Equal(HttpStatusCode.OK, viewResponse.StatusCode);

        var toggleResponse = await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(false, "Reason"));
        Assert.Equal(HttpStatusCode.Forbidden, toggleResponse.StatusCode);
    }
}
