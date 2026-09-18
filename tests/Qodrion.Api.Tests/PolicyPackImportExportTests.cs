using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.PolicyLite;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class PolicyPackImportExportTests
{
    private const string ValidPackYaml = """
        name: Custom Security Pack
        version: "1.0"
        rules:
          - ruleId: QD-CUSTOM-001
            category: Security
            severity: High
            title: Custom rule for testing.
            enabled: true
          - ruleId: QD-CUSTOM-002
            category: Architecture
            severity: Medium
            title: Another custom rule.
            enabled: false
        """;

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

    private static Task<HttpResponseMessage> PostYamlAsync(HttpClient client, string url, string yaml) =>
        client.PostAsync(url, new StringContent(yaml, Encoding.UTF8, "application/x-yaml"));

    [Fact]
    public async Task ImportValidPack_CreatesInactivePack_AndAppearsInList()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await PostYamlAsync(client, "/api/policies/packs", ValidPackYaml);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var summary = await response.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();
        Assert.Equal("Custom Security Pack", summary!.Name);
        Assert.Equal("1.0", summary.Version);
        Assert.False(summary.IsActive);

        var listResponse = await client.GetAsync("/api/policies/packs");
        var packs = await listResponse.Content.ReadFromJsonAsync<List<PolicyPackSummaryResponse>>();
        Assert.Contains(packs!, p => p.Id == summary.Id);
        // Built-in pack (seeded at first-admin-setup) is still active; the import never auto-activates.
        Assert.Contains(packs!, p => p.Name == PolicyPackSeeder.BuiltInPackName && p.IsActive);
    }

    [Theory]
    [InlineData("""
        name: Bad Pack
        version: "1.0"
        rules:
          - ruleId: QD-DUP-001
            category: Security
            severity: High
            title: First.
          - ruleId: QD-DUP-001
            category: Security
            severity: High
            title: Second, same ruleId.
        """)]
    [InlineData("""
        name: Bad Pack
        version: "1.0"
        rules:
          - ruleId: QD-BAD-001
            category: NotARealCategory
            severity: High
            title: Invalid category.
        """)]
    [InlineData("""
        name: ""
        version: "1.0"
        rules:
          - ruleId: QD-BAD-001
            category: Security
            severity: High
            title: Missing pack name.
        """)]
    public async Task ImportPack_WithSchemaViolation_ReturnsBadRequest(string invalidYaml)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await PostYamlAsync(client, "/api/policies/packs", invalidYaml);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ImportPack_WithMalformedYamlSyntax_ReturnsBadRequestWithoutLeakingException()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        const string malformedYaml = "name: [unterminated list\nversion: \"1.0\"";

        var response = await PostYamlAsync(client, "/api/policies/packs", malformedYaml);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("YamlDotNet.Core", body);
        Assert.DoesNotContain("StackTrace", body);
    }

    [Fact]
    public async Task ActivatePack_SwitchesActivePack_AndDeactivatesPrevious()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var importResponse = await PostYamlAsync(client, "/api/policies/packs", ValidPackYaml);
        var imported = await importResponse.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();

        var activateResponse = await client.PostAsync($"/api/policies/packs/{imported!.Id}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activateResponse.StatusCode);
        var activated = await activateResponse.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();
        Assert.True(activated!.IsActive);

        var activePolicyResponse = await client.GetAsync("/api/policies/active");
        var activePolicy = await activePolicyResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.Equal(imported.Id, activePolicy!.PolicyPackId);

        var listResponse = await client.GetAsync("/api/policies/packs");
        var packs = await listResponse.Content.ReadFromJsonAsync<List<PolicyPackSummaryResponse>>();
        Assert.Single(packs!, p => p.IsActive);
        Assert.False(packs!.Single(p => p.Name == PolicyPackSeeder.BuiltInPackName).IsActive);
    }

    [Fact]
    public async Task ExportPack_RoundTripsThroughImport()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var packsResponse = await client.GetAsync("/api/policies/packs");
        var packs = await packsResponse.Content.ReadFromJsonAsync<List<PolicyPackSummaryResponse>>();
        var builtInPackId = packs!.Single(p => p.Name == PolicyPackSeeder.BuiltInPackName).Id;

        var exportResponse = await client.GetAsync($"/api/policies/packs/{builtInPackId}/export");
        Assert.Equal(HttpStatusCode.OK, exportResponse.StatusCode);
        var exportedYaml = await exportResponse.Content.ReadAsStringAsync();
        Assert.Contains(PolicyPackSeeder.BuiltInPackName, exportedYaml);
        Assert.Contains("QD-DOTNET-SEC-001", exportedYaml);

        var reimportResponse = await PostYamlAsync(client, "/api/policies/packs", exportedYaml);
        Assert.Equal(HttpStatusCode.OK, reimportResponse.StatusCode);
        var reimported = await reimportResponse.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();
        Assert.Equal(PolicyPackSeeder.BuiltInPackName, reimported!.Name);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var reimportedRuleCount = await db.PolicyRules.CountAsync(r => r.PolicyPackId == reimported.Id);
        Assert.Equal(BuiltInRuleCatalog.All.Count, reimportedRuleCount);
    }

    [Fact]
    public async Task ImportAndActivate_WriteAuditLogEntries()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var importResponse = await PostYamlAsync(client, "/api/policies/packs", ValidPackYaml);
        var imported = await importResponse.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();
        await client.PostAsync($"/api/policies/packs/{imported!.Id}/activate", null);

        var importLogs = await client.GetAsync("/api/audit-logs?action=PolicyPackImported");
        var imports = await importLogs.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(imports!, l => l.EntityId == imported.Id.ToString());

        var activateLogs = await client.GetAsync("/api/audit-logs?action=PolicyPackActivated");
        var activations = await activateLogs.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(activations!, l => l.EntityId == imported.Id.ToString());
    }

    [Fact]
    public async Task Viewer_CannotAccessPackEndpoints_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var token = await CreateUserAndLoginAsync(client, adminToken, "viewer1", "Viewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var listResponse = await client.GetAsync("/api/policies/packs");
        Assert.Equal(HttpStatusCode.Forbidden, listResponse.StatusCode);

        var importResponse = await PostYamlAsync(client, "/api/policies/packs", ValidPackYaml);
        Assert.Equal(HttpStatusCode.Forbidden, importResponse.StatusCode);

        var activateResponse = await client.PostAsync($"/api/policies/packs/{Guid.NewGuid()}/activate", null);
        Assert.Equal(HttpStatusCode.Forbidden, activateResponse.StatusCode);
    }

    [Theory]
    [InlineData("Reviewer")]
    [InlineData("Approver")]
    public async Task ReviewerAndApprover_CanListPacks_ButCannotImportOrActivate_ReturnsForbidden(string role)
    {
        // QODR-0076 — GET /api/policies/packs was relaxed so a Reviewer can see which
        // packs exist before proposing a PackActivation change-request; the mutating
        // import/activate endpoints remain Admin-only.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var token = await CreateUserAndLoginAsync(client, adminToken, role.ToLowerInvariant() + "1", role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var listResponse = await client.GetAsync("/api/policies/packs");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        var importResponse = await PostYamlAsync(client, "/api/policies/packs", ValidPackYaml);
        Assert.Equal(HttpStatusCode.Forbidden, importResponse.StatusCode);

        var activateResponse = await client.PostAsync($"/api/policies/packs/{Guid.NewGuid()}/activate", null);
        Assert.Equal(HttpStatusCode.Forbidden, activateResponse.StatusCode);
    }

    [Fact]
    public async Task GetActivePolicy_OnlyReturnsCallersTenantPack_NotAnotherTenantsNewerActivePack()
    {
        // Regression test for the QODR-0074 TenantId-scoping fix: before this fix,
        // GetActivePackAsync had no tenant filter at all and ordered by CreatedAtUtc
        // descending, so a *different* tenant's more-recently-activated pack could be
        // returned instead of the caller's own tenant's pack.
        // QODR-0094 note: since the endpoint now resolves "the tenant" from the
        // caller's JWT claim (not db.Tenants.FirstAsync()), this also proves
        // claim-based resolution genuinely works, not just that a Where(TenantId==)
        // filter exists.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "Other Co" };
            var otherPack = new PolicyPack
            {
                Id = Guid.NewGuid(),
                TenantId = otherTenant.Id,
                Name = "Other Tenant Pack",
                Version = "9.9",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow.AddDays(1), // deliberately newer than the caller's built-in pack
            };
            db.AddRange(otherTenant, otherPack);
            await db.SaveChangesAsync();
        }

        var activeResponse = await client.GetAsync("/api/policies/active");
        Assert.Equal(HttpStatusCode.OK, activeResponse.StatusCode);
        var active = await activeResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.Equal(PolicyPackSeeder.BuiltInPackName, active!.Name);

        var listResponse = await client.GetAsync("/api/policies/packs");
        var packs = await listResponse.Content.ReadFromJsonAsync<List<PolicyPackSummaryResponse>>();
        Assert.DoesNotContain(packs!, p => p.Name == "Other Tenant Pack");
    }
}
