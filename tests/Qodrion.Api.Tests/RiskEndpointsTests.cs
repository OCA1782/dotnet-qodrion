using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class RiskEndpointsTests
{
    private static async Task<(HttpClient client, string adminToken, Guid tenantId)> CreateClientWithAdminAsync(CustomWebApplicationFactory factory)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");
        client.DefaultRequestHeaders.Authorization = null;

        return (client, login.Token, me!.TenantId);
    }

    private static async Task<string> CreateUserAndLoginAsync(HttpClient client, string adminToken, string username, string role)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await client.PostAsJsonAsync("/api/users", new CreateUserRequest(username, username, "Str0ngP@ssw0rd!", role));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        return login!.Token;
    }

    /// <summary>QODR-0096 — bkz. `UserEndpointsTests.SeedOtherTenantAdminAndLoginAsync` ile aynı desen.</summary>
    private static async Task<string> SeedOtherTenantAdminAndLoginAsync(CustomWebApplicationFactory factory, string username)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo" };
        var hasher = new PasswordHasher<User>();
        var otherAdmin = new User
        {
            Id = Guid.NewGuid(),
            TenantId = otherTenant.Id,
            DisplayName = "Other Admin",
            Username = username,
            PasswordHash = string.Empty,
            Role = UserRole.Admin,
            Status = UserStatus.Active,
        };
        otherAdmin.PasswordHash = hasher.HashPassword(otherAdmin, "Str0ngP@ssw0rd!");

        db.AddRange(otherTenant, otherAdmin);
        await db.SaveChangesAsync();

        var client = factory.CreateClient();
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        return login!.Token;
    }

    private static async Task<Guid> SeedScanRunWithBlockedRiskScoreAsync(CustomWebApplicationFactory factory, Guid tenantId, int overallScore = 85)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash", Criticality = ProjectCriticality.High };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var riskScore = new RiskScore
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            OverallScore = overallScore,
            GateResult = GateResult.Block,
            FactorsJson = """{"SeverityFactor":100,"BusinessCriticalityFactor":75,"BlastRadiusFactor":100,"TestCoverageRiskFactor":0,"ConfidenceFactor":100}""",
        };

        db.AddRange(project, scanRun, riskScore);
        await db.SaveChangesAsync();
        return scanRun.Id;
    }

    [Fact]
    public async Task GetRiskScore_ReturnsOverallScoreAndFactorBreakdown()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);

        var response = await client.GetAsync($"/api/scans/{scanRunId}/risk-score");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<RiskScoreResponse>();
        Assert.Equal(85, body!.OverallScore);
        Assert.Equal("Block", body.GateResult);
        Assert.Equal(100, body.SeverityFactor);
        Assert.Equal(75, body.BusinessCriticalityFactor);
    }

    [Fact]
    public async Task GetRiskScore_ForScanWithoutRiskScoreYet_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/scans/{Guid.NewGuid()}/risk-score");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetRiskScore_ForAnotherTenantsScan_ReturnsNotFound()
    {
        // QODR-0122 — daha önce bu uç hiç tenant kontrolü yapmıyordu.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-risk");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var meResponse = await client.GetFromJsonAsync<MeResponse>("/api/me");
        var otherScanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, meResponse!.TenantId);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var response = await client.GetAsync($"/api/scans/{otherScanRunId}/risk-score");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GateOverride_OnBlockedGate_Succeeds_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("Hotfix için gerekli, güvenlik ekibi onayladı.", 24));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<GateOverrideResponse>();
        Assert.Equal(scanRunId, body!.ScanRunId);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var logsResponse = await client.GetAsync("/api/audit-logs?action=SecurityGateBypassed");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<Qodrion.Api.Audit.AuditLogResponse>>();
        Assert.Contains(logs!, l => l.EntityId == body.Id.ToString());

        var riskScoreResponse = await client.GetAsync($"/api/scans/{scanRunId}/risk-score");
        var riskScore = await riskScoreResponse.Content.ReadFromJsonAsync<RiskScoreResponse>();
        Assert.True(riskScore!.IsGateOverridden);
        Assert.Equal("Block", riskScore.GateResult);
        Assert.NotNull(riskScore.GateOverrideExpiresAtUtc);
    }

    [Fact]
    public async Task GateOverride_WhenGateIsNotBlocked_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var riskScore = await db.RiskScores.SingleAsync(r => r.ScanRunId == scanRunId);
            riskScore.GateResult = GateResult.Pass;
            await db.SaveChangesAsync();
        }

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var response = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("Reason.", 24));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task GateOverride_WhenActiveOverrideAlreadyExists_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);
        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var first = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("First override.", 24));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("Second override.", 24));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task GateOverride_WithoutReason_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);
        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("", 24));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(73)]
    public async Task GateOverride_WithValidHoursOutsideAllowedRange_ReturnsBadRequest(int validHours)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);
        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("Reason.", validHours));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GateOverride_AdminRole_ReturnsForbidden()
    {
        // v6.1 §4: Break-glass yetkisi yalnızca Approver rolündedir; Admin yapamaz.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("Reason.", 24));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GateOverride_ReviewerRole_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var scanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, tenantId);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var response = await client.PostAsJsonAsync($"/api/scans/{scanRunId}/gate-override",
            new GateOverrideRequest("Reason.", 24));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GateOverride_ForAnotherTenantsScan_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-gate-override");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var meResponse = await client.GetFromJsonAsync<MeResponse>("/api/me");
        var otherScanRunId = await SeedScanRunWithBlockedRiskScoreAsync(factory, meResponse!.TenantId);

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var response = await client.PostAsJsonAsync($"/api/scans/{otherScanRunId}/gate-override",
            new GateOverrideRequest("Reason.", 24));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
