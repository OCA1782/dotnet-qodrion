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

public class PatchRunEndpointsTests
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

        return (client, login.Token, me!.TenantId);
    }

    private static async Task<Guid> SeedEligibleFindingAsync(CustomWebApplicationFactory factory, Guid tenantId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "QD-DOTNET-SEC-001",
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

        db.AddRange(project, scanRun, finding);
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

    private static async Task<RemediationPlanResponse> CreateAndApprovePlanAsync(
        HttpClient client, string adminToken, Guid findingId, string approverUsername = "approver-patch")
    {
        // Plan oluşturma Admin/Reviewer, onay yalnızca Approver yetkisidir (v6.1 §4).
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans", new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest(approverUsername, approverUsername, "Str0ngP@ssw0rd!", "Approver"));
        var approverLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(approverUsername, "Str0ngP@ssw0rd!"));
        var approverToken = (await approverLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var approveResponse = await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);
        var approved = (await approveResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        return approved;
    }

    [Fact]
    public async Task DryRun_OnApprovedPlan_CreatesQueuedPatchRun_AndAuditLogsDryRunStarted()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var plan = await CreateAndApprovePlanAsync(client, adminToken, findingId);

        var dryRunResponse = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan.Id}/dry-run", new TriggerDryRunRequest("C:/fake/repo"));

        Assert.Equal(HttpStatusCode.Created, dryRunResponse.StatusCode);
        var patchRun = await dryRunResponse.Content.ReadFromJsonAsync<PatchRunResponse>();
        Assert.Equal("Queued", patchRun!.Status);
        Assert.Equal(plan.Id, patchRun.RemediationPlanId);

        var logsResponse = await client.GetAsync("/api/audit-logs?action=DryRunStarted");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(logs!, l => l.EntityId == patchRun.Id.ToString());
    }

    [Fact]
    public async Task DryRun_OnPendingApprovalPlan_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans", new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var dryRunResponse = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan!.Id}/dry-run", new TriggerDryRunRequest("C:/fake/repo"));

        Assert.Equal(HttpStatusCode.Conflict, dryRunResponse.StatusCode);
    }

    [Fact]
    public async Task DryRun_OnRejectedPlan_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans", new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("approver-patch", "approver-patch", "Str0ngP@ssw0rd!", "Approver"));
        var approverLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("approver-patch", "Str0ngP@ssw0rd!"));
        var approverToken = (await approverLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var rejectResponse = await client.PostAsJsonAsync($"/api/remediation-plans/{plan!.Id}/reject", new RejectRemediationPlanRequest("Not needed"));
        Assert.Equal(HttpStatusCode.OK, rejectResponse.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var dryRunResponse = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan.Id}/dry-run", new TriggerDryRunRequest("C:/fake/repo"));

        Assert.Equal(HttpStatusCode.Conflict, dryRunResponse.StatusCode);
    }

    [Fact]
    public async Task DryRun_ForUnknownPlan_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{Guid.NewGuid()}/dry-run", new TriggerDryRunRequest("C:/fake/repo"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetPatchRun_ReturnsDiffTextReadFromDiskViaDiffRef()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var plan = await CreateAndApprovePlanAsync(client, adminToken, findingId);

        Guid patchRunId;
        string diffPath = Path.Combine(Path.GetTempPath(), "qodrion-tests-remediation-diff-" + Guid.NewGuid() + ".diff");
        await File.WriteAllTextAsync(diffPath, "--- a/src/Settings.cs\n+++ b/src/Settings.cs\n");
        try
        {
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var patchRun = new PatchRun
                {
                    Id = Guid.NewGuid(),
                    RemediationPlanId = plan.Id,
                    Status = PatchRunStatus.DryRunSucceeded,
                    DiffRef = diffPath,
                    CompletedAtUtc = DateTime.UtcNow,
                };
                db.PatchRuns.Add(patchRun);
                await db.SaveChangesAsync();
                patchRunId = patchRun.Id;
            }

            var response = await client.GetAsync($"/api/patch-runs/{patchRunId}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<PatchRunResponse>();
            Assert.Equal("DryRunSucceeded", body!.Status);
            Assert.Equal("--- a/src/Settings.cs\n+++ b/src/Settings.cs\n", body.DiffText);

            var validationResponse = await client.GetAsync($"/api/remediation-plans/{plan.Id}/validation-result");
            Assert.Equal(HttpStatusCode.OK, validationResponse.StatusCode);
            var validationBody = await validationResponse.Content.ReadFromJsonAsync<PatchRunResponse>();
            Assert.Equal(patchRunId, validationBody!.Id);
        }
        finally
        {
            File.Delete(diffPath);
        }
    }

    [Fact]
    public async Task GetPatchRun_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/patch-runs/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ValidationResult_ForPlanWithoutPatchRun_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var plan = await CreateAndApprovePlanAsync(client, adminToken, findingId);

        var response = await client.GetAsync($"/api/remediation-plans/{plan.Id}/validation-result");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ValidationResult_ForUnknownPlan_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/remediation-plans/{Guid.NewGuid()}/validation-result");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetPatchRunAndValidationResult_ForAnotherTenantsPlan_ReturnsNotFound()
    {
        // QODR-0096 — daha önce GET /api/patch-runs/{id} ve
        // GET /api/remediation-plans/{id}/validation-result hiçbir tenant
        // kontrolü yapmıyordu (RemediationPlan zaten kendi TenantId'sine
        // sahip olsa da hiç karşılaştırılmıyordu).
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-patchrun");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var otherMe = await client.GetFromJsonAsync<MeResponse>("/api/me");
        var otherFindingId = await SeedEligibleFindingAsync(factory, otherMe!.TenantId);
        var otherPlan = await CreateAndApprovePlanAsync(client, otherAdminToken, otherFindingId, "approver-patch-other");

        var otherDryRunResponse = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{otherPlan.Id}/dry-run", new TriggerDryRunRequest("C:/fake/repo"));
        var otherPatchRun = await otherDryRunResponse.Content.ReadFromJsonAsync<PatchRunResponse>();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var patchRunResponse = await client.GetAsync($"/api/patch-runs/{otherPatchRun!.Id}");
        Assert.Equal(HttpStatusCode.NotFound, patchRunResponse.StatusCode);

        var validationResponse = await client.GetAsync($"/api/remediation-plans/{otherPlan.Id}/validation-result");
        Assert.Equal(HttpStatusCode.NotFound, validationResponse.StatusCode);
    }
}
