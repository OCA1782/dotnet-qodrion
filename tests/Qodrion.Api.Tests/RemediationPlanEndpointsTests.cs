using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Remediation;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class RemediationPlanEndpointsTests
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

    private static async Task<Guid> SeedEligibleFindingAsync(CustomWebApplicationFactory factory, string ruleId = "QD-DOTNET-SEC-001")
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = ruleId,
            Title = "Hardcoded secret detected.",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            LineStart = 5,
            EvidenceType = "regex-match",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
        };

        db.AddRange(tenant, project, scanRun, finding);
        await db.SaveChangesAsync();

        return finding.Id;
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

    private static async Task<Guid> SeedIneligibleFindingAsync(CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "QD-DOTNET-ARCH-001",
            Title = "Business logic in controller.",
            Category = FindingCategory.Architecture,
            Severity = FindingSeverity.High,
            Confidence = FindingConfidence.Medium,
            FilePath = "src/HomeController.cs",
            EvidenceType = "syntax-match",
            AnalyzerName = "RoslynArchitectureAnalyzer",
            AnalyzerVersion = "1.0.0",
        };

        db.AddRange(tenant, project, scanRun, finding);
        await db.SaveChangesAsync();

        return finding.Id;
    }

    [Fact]
    public async Task CreatePlan_WithEligibleFinding_Succeeds_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory);

        var response = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var plan = await response.Content.ReadFromJsonAsync<RemediationPlanResponse>();
        Assert.Equal("PendingApproval", plan!.Status);
        Assert.Equal("AutoTemplate", plan.Strategy);
        Assert.Contains(findingId, plan.FindingIds);

        var logsResponse = await client.GetAsync("/api/audit-logs?action=RemediationPlanCreated");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(logs!, l => l.EntityId == plan.Id.ToString());
    }

    [Fact]
    public async Task CreatePlan_WithIneligibleFinding_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedIneligibleFindingAsync(factory);

        var response = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreatePlan_WithUnknownFinding_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([Guid.NewGuid()], null));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Approver_CanApprovePlan_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var approveResponse = await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        var approved = await approveResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();
        Assert.Equal("Approved", approved!.Status);
        Assert.NotNull(approved.ApprovedAtUtc);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var logsResponse = await client.GetAsync("/api/audit-logs?action=RemediationApproved");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Single(logs!);
    }

    [Fact]
    public async Task Reviewer_CannotApproveOrRejectPlan_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var approveResponse = await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, approveResponse.StatusCode);

        var rejectResponse = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan.Id}/reject", new RejectRemediationPlanRequest("Not needed"));
        Assert.Equal(HttpStatusCode.Forbidden, rejectResponse.StatusCode);
    }

    [Fact]
    public async Task Reject_WithoutReason_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var response = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan!.Id}/reject", new RejectRemediationPlanRequest(""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ApproveOrReject_OnNonPendingPlan_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);

        var secondApprove = await client.PostAsync($"/api/remediation-plans/{plan.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, secondApprove.StatusCode);

        var rejectAfterApprove = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan.Id}/reject", new RejectRemediationPlanRequest("Too late"));
        Assert.Equal(HttpStatusCode.Conflict, rejectAfterApprove.StatusCode);
    }

    [Fact]
    public async Task GetPlan_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/remediation-plans/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
