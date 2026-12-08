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

    private static async Task<string> CreateUserAndLoginAsync(HttpClient client, string adminToken, string username, string role)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await client.PostAsJsonAsync("/api/users", new CreateUserRequest(username, username, "Str0ngP@ssw0rd!", role));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        return login!.Token;
    }

    private static async Task<Guid> SeedEligibleFindingAsync(
        CustomWebApplicationFactory factory, Guid tenantId, string ruleId = "QD-DOTNET-SEC-001", bool seedTenantRow = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        if (seedTenantRow)
        {
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "OtherCo" });
        }

        var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash" };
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

    private static async Task<Guid> SeedIneligibleFindingAsync(CustomWebApplicationFactory factory, Guid tenantId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash" };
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

        db.AddRange(project, scanRun, finding);
        await db.SaveChangesAsync();

        return finding.Id;
    }

    [Fact]
    public async Task CreatePlan_WithEligibleFinding_Succeeds_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);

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
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedIneligibleFindingAsync(factory, tenantId);

        var response = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreatePlan_WithUnknownFinding_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([Guid.NewGuid()], null));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Approver_CanApprovePlan_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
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
    public async Task MultiApproverThreshold_FirstApprovalDoesNotApply_SecondDistinctApprovalDoes()
    {
        // QODR-0116 — N-of-M: RequiredApprovalCount=2 iken tek bir onay
        // yeterli olmamalı; iki FARKLI approver onaylayınca plan gerçekten
        // Approved'a geçmeli.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null, RequiredApprovalCount: 2));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();
        Assert.Equal(2, plan!.RequiredApprovalCount);
        Assert.Equal(0, plan.ApprovedCount);

        var approver1Token = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approver1Token);
        var firstApproveResponse = await client.PostAsync($"/api/remediation-plans/{plan.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, firstApproveResponse.StatusCode);
        var afterFirst = await firstApproveResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();
        Assert.Equal("PendingApproval", afterFirst!.Status);
        Assert.Equal(1, afterFirst.ApprovedCount);

        var approver2Token = await CreateUserAndLoginAsync(client, adminToken, "approver2", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approver2Token);
        var secondApproveResponse = await client.PostAsync($"/api/remediation-plans/{plan.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, secondApproveResponse.StatusCode);
        var afterSecond = await secondApproveResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();
        Assert.Equal("Approved", afterSecond!.Status);
        Assert.Equal(2, afterSecond.ApprovedCount);
    }

    [Fact]
    public async Task SameApprover_CannotApproveTwice_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null, RequiredApprovalCount: 2));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var firstApproveResponse = await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, firstApproveResponse.StatusCode);

        var secondApproveResponse = await client.PostAsync($"/api/remediation-plans/{plan.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, secondApproveResponse.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task CreatePlan_WithRequiredApprovalCountOutsideAllowedRange_ReturnsBadRequest(int requiredApprovalCount)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var response = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null, requiredApprovalCount));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Reviewer_CannotApproveOrRejectPlan_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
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
    public async Task Admin_CannotApproveOrReject_ReturnsForbidden()
    {
        // v6.1 §4: remediation onay/red yetkisi yalnızca Approver rolündedir.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var approve = await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);
        var reject = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan.Id}/reject", new RejectRemediationPlanRequest("No."));

        Assert.Equal(HttpStatusCode.Forbidden, approve.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reject.StatusCode);
    }

    [Fact]
    public async Task Reject_WithoutReason_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan!.Id}/reject", new RejectRemediationPlanRequest(""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ApproveOrReject_OnNonPendingPlan_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);

        var secondApprove = await client.PostAsync($"/api/remediation-plans/{plan.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, secondApprove.StatusCode);

        var rejectAfterApprove = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{plan.Id}/reject", new RejectRemediationPlanRequest("Too late"));
        Assert.Equal(HttpStatusCode.Conflict, rejectAfterApprove.StatusCode);
    }

    [Fact]
    public async Task MarkApplied_RecordsDeveloperCommit_AndAuditLog_ButOnlyOnceAndOnlyWhenApproved()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        // Onaylanmadan uygulandı bildirilemez.
        var early = await client.PostAsJsonAsync($"/api/remediation-plans/{plan!.Id}/mark-applied",
            new MarkRemediationAppliedRequest("a1b2c3d", null, null));
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        await client.PostAsync($"/api/remediation-plans/{plan.Id}/approve", null);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // Commit referansı zorunlu.
        var blank = await client.PostAsJsonAsync($"/api/remediation-plans/{plan.Id}/mark-applied",
            new MarkRemediationAppliedRequest("  ", null, null));
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        var response = await client.PostAsJsonAsync($"/api/remediation-plans/{plan.Id}/mark-applied",
            new MarkRemediationAppliedRequest(" a1b2c3d ", "fix/sql", "Elle uygulandı"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var applied = await response.Content.ReadFromJsonAsync<RemediationPlanResponse>();
        Assert.Equal("a1b2c3d", applied!.AppliedCommitRef);
        Assert.Equal("fix/sql", applied.AppliedBranch);
        Assert.Equal("Elle uygulandı", applied.AppliedNote);
        Assert.NotNull(applied.AppliedAtUtc);
        Assert.NotNull(applied.AppliedByUserId);

        // Kayıt kalıcıdır (GET'te de görünür) ve ikinci bildirim reddedilir.
        var fetched = await client.GetFromJsonAsync<RemediationPlanResponse>($"/api/remediation-plans/{plan.Id}");
        Assert.Equal("a1b2c3d", fetched!.AppliedCommitRef);
        var again = await client.PostAsJsonAsync($"/api/remediation-plans/{plan.Id}/mark-applied",
            new MarkRemediationAppliedRequest("other", null, null));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        var logs = await client.GetFromJsonAsync<List<AuditLogResponse>>("/api/audit-logs?action=RemediationAppliedByDeveloper");
        Assert.Single(logs!);
        Assert.Equal(plan.Id.ToString(), logs![0].EntityId);
    }

    [Fact]
    public async Task MarkApplied_ByApprover_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var findingId = await SeedEligibleFindingAsync(factory, tenantId);
        var createResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([findingId], null));
        var plan = await createResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        await client.PostAsync($"/api/remediation-plans/{plan!.Id}/approve", null);

        var response = await client.PostAsJsonAsync($"/api/remediation-plans/{plan.Id}/mark-applied",
            new MarkRemediationAppliedRequest("a1b2c3d", null, null));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetPlan_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/remediation-plans/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreatePlan_WithAnotherTenantsFinding_ReturnsNotFound()
    {
        // QODR-0097 — daha önce bulunan finding'lerin ÇAĞIRANIN tenant'ına
        // ait olup olmadığı kontrol edilmiyordu: başka bir tenant'ın
        // bulgusu bu tenant'ın remediation planına "adopte edilebiliyordu".
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var otherFindingId = await SeedEligibleFindingAsync(factory, Guid.NewGuid(), seedTenantRow: true);

        var response = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([otherFindingId], null));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ApproveRejectDryRun_ForAnotherTenantsPlan_ReturnsNotFound()
    {
        // QODR-0097 — daha önce bu üç uç da tenant kontrolü yapmıyordu
        // (RemediationPlan zaten kendi TenantId'sine sahip, ama hiç
        // karşılaştırılmıyordu).
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-plan");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");
        var otherFindingId = await SeedEligibleFindingAsync(factory, me!.TenantId);
        var otherCreateResponse = await client.PostAsJsonAsync("/api/remediation-plans",
            new CreateRemediationPlanRequest([otherFindingId], null));
        var otherPlan = await otherCreateResponse.Content.ReadFromJsonAsync<RemediationPlanResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var approveResponse = await client.PostAsync($"/api/remediation-plans/{otherPlan!.Id}/approve", null);
        Assert.Equal(HttpStatusCode.NotFound, approveResponse.StatusCode);

        var rejectResponse = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{otherPlan.Id}/reject", new RejectRemediationPlanRequest("Not mine"));
        Assert.Equal(HttpStatusCode.NotFound, rejectResponse.StatusCode);

        // Dry-run Admin/Reviewer yetkisidir; Approver'ın yetkisi değil.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var dryRunResponse = await client.PostAsJsonAsync(
            $"/api/remediation-plans/{otherPlan.Id}/dry-run", new TriggerDryRunRequest("C:/fake/repo"));
        Assert.Equal(HttpStatusCode.NotFound, dryRunResponse.StatusCode);
    }
}
