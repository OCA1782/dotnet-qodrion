using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.PolicyLite;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class PolicyChangeRequestTests
{
    private const string CustomPackYaml = """
        name: Change Request Test Pack
        version: "1.0"
        rules:
          - ruleId: QD-CR-TEST-001
            category: Security
            severity: High
            title: Rule used for change-request tests.
            enabled: true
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
    public async Task ReviewerCanProposeRuleToggle_WithoutImmediatelyChangingIt()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var response = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Too noisy for now.", null));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();
        Assert.Equal("Pending", created!.Status);
        Assert.Equal("RuleToggle", created.Type);
        Assert.Equal("QD-DOTNET-SEC-001", created.TargetId);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var activeResponse = await client.GetAsync("/api/policies/active");
        var active = await activeResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.True(active!.Rules.Single(r => r.RuleId == "QD-DOTNET-SEC-001").IsEnabled);
    }

    [Fact]
    public async Task ProposeRuleToggle_ExposesProposedIsEnabledAndRuleTitle()
    {
        // QODR-0086 — daha önce yalnızca ham TargetId dönüyordu; artık
        // önerinin gerçek içeriği (enable/disable + kural başlığı) de
        // response'ta görünür.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var response = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Too noisy for now.", null));
        var created = await response.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        Assert.False(created!.ProposedIsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(created.RuleTitle));
        Assert.Null(created.TargetPackName);

        var listResponse = await client.GetAsync("/api/policies/change-requests");
        var list = await listResponse.Content.ReadFromJsonAsync<List<PolicyChangeRequestResponse>>();
        var fromList = list!.Single(r => r.Id == created.Id);
        Assert.Equal(created.RuleTitle, fromList.RuleTitle);
        Assert.False(fromList.ProposedIsEnabled);
    }

    [Fact]
    public async Task ProposePackActivation_ExposesTargetPackNameAndVersion()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var importResponse = await PostYamlAsync(client, "/api/policies/packs", CustomPackYaml);
        var imported = await importResponse.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("PackActivation", null, null, null, imported!.Id));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        Assert.Equal(imported.Name, proposed!.TargetPackName);
        Assert.Equal(imported.Version, proposed.TargetPackVersion);
        Assert.Null(proposed.ProposedIsEnabled);
    }

    [Fact]
    public async Task ApproverApprovingRuleToggle_ActuallyAppliesTheChange_AndAuditsIt()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Too noisy for now.", null));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var approveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed!.Id}/approve", null);

        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        var approved = await approveResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();
        Assert.Equal("Approved", approved!.Status);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var activeResponse = await client.GetAsync("/api/policies/active");
        var active = await activeResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        var rule = active!.Rules.Single(r => r.RuleId == "QD-DOTNET-SEC-001");
        Assert.False(rule.IsEnabled);
        Assert.Equal("Too noisy for now.", rule.DisabledReason);

        var auditResponse = await client.GetAsync("/api/audit-logs?action=PolicyChangeApproved");
        var audits = await auditResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(audits!, a => a.EntityId == proposed.Id.ToString());
    }

    [Fact]
    public async Task ApproverApprovingPackActivation_ActuallyActivatesThePack()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var importResponse = await PostYamlAsync(client, "/api/policies/packs", CustomPackYaml);
        var imported = await importResponse.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("PackActivation", null, null, null, imported!.Id));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var approveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed!.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var activeResponse = await client.GetAsync("/api/policies/active");
        var active = await activeResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.Equal(imported.Id, active!.PolicyPackId);
    }

    [Fact]
    public async Task UserCannotApproveTheirOwnChangeRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        // Admin is both allowed to propose and (normally) approve; four-eyes still applies.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Self-proposed.", null));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var approveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed!.Id}/approve", null);

        Assert.Equal(HttpStatusCode.BadRequest, approveResponse.StatusCode);

        var activeResponse = await client.GetAsync("/api/policies/active");
        var active = await activeResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.True(active!.Rules.Single(r => r.RuleId == "QD-DOTNET-SEC-001").IsEnabled);
    }

    [Fact]
    public async Task MultiApproverThreshold_FirstApprovalDoesNotApply_SecondDistinctApprovalDoes()
    {
        // QODR-0116 — N-of-M: RequiredApprovalCount=2 iken tek bir onay
        // yeterli olmamalı; iki FARKLI approver onaylayınca değişiklik
        // gerçekten uygulanmalı.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Too noisy for now.", null, RequiredApprovalCount: 2));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();
        Assert.Equal(2, proposed!.RequiredApprovalCount);
        Assert.Equal(0, proposed.ApprovedCount);

        var approver1Token = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approver1Token);
        var firstApproveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, firstApproveResponse.StatusCode);
        var afterFirst = await firstApproveResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();
        Assert.Equal("Pending", afterFirst!.Status);
        Assert.Equal(1, afterFirst.ApprovedCount);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var stillEnabledResponse = await client.GetAsync("/api/policies/active");
        var stillEnabled = await stillEnabledResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.True(stillEnabled!.Rules.Single(r => r.RuleId == "QD-DOTNET-SEC-001").IsEnabled);

        var approver2Token = await CreateUserAndLoginAsync(client, adminToken, "approver2", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approver2Token);
        var secondApproveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, secondApproveResponse.StatusCode);
        var afterSecond = await secondApproveResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();
        Assert.Equal("Approved", afterSecond!.Status);
        Assert.Equal(2, afterSecond.ApprovedCount);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var nowDisabledResponse = await client.GetAsync("/api/policies/active");
        var nowDisabled = await nowDisabledResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.False(nowDisabled!.Rules.Single(r => r.RuleId == "QD-DOTNET-SEC-001").IsEnabled);
    }

    [Fact]
    public async Task SameApprover_CannotApproveTwice_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Too noisy for now.", null, RequiredApprovalCount: 2));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var firstApproveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed!.Id}/approve", null);
        Assert.Equal(HttpStatusCode.OK, firstApproveResponse.StatusCode);

        var secondApproveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, secondApproveResponse.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task CreateChangeRequest_WithRequiredApprovalCountOutsideAllowedRange_ReturnsBadRequest(int requiredApprovalCount)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Reason.", null, requiredApprovalCount));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ApproverCanRejectChangeRequest_WithReason_AndItHasNoEffect()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Too noisy for now.", null));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var rejectResponse = await client.PostAsJsonAsync($"/api/policies/change-requests/{proposed!.Id}/reject",
            new RejectPolicyChangeRequest("Not justified yet."));

        Assert.Equal(HttpStatusCode.OK, rejectResponse.StatusCode);
        var rejected = await rejectResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();
        Assert.Equal("Rejected", rejected!.Status);
        Assert.Equal("Not justified yet.", rejected.RejectionReason);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var activeResponse = await client.GetAsync("/api/policies/active");
        var active = await activeResponse.Content.ReadFromJsonAsync<ActivePolicyResponse>();
        Assert.True(active!.Rules.Single(r => r.RuleId == "QD-DOTNET-SEC-001").IsEnabled);
    }

    [Fact]
    public async Task RejectingWithoutReason_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Reason.", null));
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);
        var rejectResponse = await client.PostAsJsonAsync($"/api/policies/change-requests/{proposed!.Id}/reject",
            new RejectPolicyChangeRequest(""));

        Assert.Equal(HttpStatusCode.BadRequest, rejectResponse.StatusCode);
    }

    [Fact]
    public async Task AdminCanStillToggleRuleDirectly_BypassingApprovalFlow()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PatchAsJsonAsync("/api/policies/rules/QD-DOTNET-SEC-001",
            new UpdatePolicyRuleRequest(false, "Admin override."));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<PolicyRuleResponse>();
        Assert.False(updated!.IsEnabled);
    }

    [Theory]
    [InlineData("Viewer")]
    public async Task ViewerCannot_ProposeOrListOrApprove(string role)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var token = await CreateUserAndLoginAsync(client, adminToken, role.ToLowerInvariant() + "1", role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Reason.", null));
        Assert.Equal(HttpStatusCode.Forbidden, proposeResponse.StatusCode);

        var listResponse = await client.GetAsync("/api/policies/change-requests");
        Assert.Equal(HttpStatusCode.Forbidden, listResponse.StatusCode);

        var approveResponse = await client.PostAsync($"/api/policies/change-requests/{Guid.NewGuid()}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, approveResponse.StatusCode);
    }

    [Fact]
    public async Task ReviewerCannotApproveOrReject_OnlyProposeAndList()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var proposeResponse = await client.PostAsJsonAsync("/api/policies/change-requests",
            new CreatePolicyChangeRequestRequest("RuleToggle", "QD-DOTNET-SEC-001", false, "Reason.", null));
        Assert.Equal(HttpStatusCode.Created, proposeResponse.StatusCode);
        var proposed = await proposeResponse.Content.ReadFromJsonAsync<PolicyChangeRequestResponse>();

        var listResponse = await client.GetAsync("/api/policies/change-requests");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        var approveResponse = await client.PostAsync($"/api/policies/change-requests/{proposed!.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, approveResponse.StatusCode);
    }

    private const string DiffTestPackYaml = """
        name: Diff Test Pack
        version: "1.0"
        rules:
          - ruleId: QD-DOTNET-SEC-001
            category: Security
            severity: Critical
            title: Hardcoded secret/token/password tespit edildi.
            enabled: true
          - ruleId: QD-DOTNET-SEC-002
            category: Security
            severity: Critical
            title: Public endpoint üzerinde auth attribute eksikliği tespit edildi.
            enabled: true
          - ruleId: QD-NEW-CUSTOM-RULE-001
            category: Security
            severity: Medium
            title: Brand new custom rule not in the built-in pack.
            enabled: true
        """;

    [Fact]
    public async Task GetPackDiff_ClassifiesAddedRemovedChangedAndUnchangedRules()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var importResponse = await PostYamlAsync(client, "/api/policies/packs", DiffTestPackYaml);
        var imported = await importResponse.Content.ReadFromJsonAsync<PolicyPackSummaryResponse>();

        var diffResponse = await client.GetAsync($"/api/policies/packs/{imported!.Id}/diff");
        Assert.Equal(HttpStatusCode.OK, diffResponse.StatusCode);
        var diff = await diffResponse.Content.ReadFromJsonAsync<List<PolicyRuleDiffEntry>>();

        // QD-DOTNET-SEC-001: built-in pack'te de Critical/enabled — Unchanged.
        Assert.Equal("Unchanged", diff!.Single(d => d.RuleId == "QD-DOTNET-SEC-001").ChangeType);
        // QD-DOTNET-SEC-002: built-in pack'te High, burada Critical — Changed.
        Assert.Equal("Changed", diff.Single(d => d.RuleId == "QD-DOTNET-SEC-002").ChangeType);
        // Yalnızca bu pack'te var — Added.
        Assert.Equal("Added", diff.Single(d => d.RuleId == "QD-NEW-CUSTOM-RULE-001").ChangeType);
        // Yalnızca built-in pack'te var (bu pack'e dahil değil) — Removed.
        Assert.Equal("Removed", diff.Single(d => d.RuleId == "QD-DOTNET-ARCH-001").ChangeType);
    }

    [Fact]
    public async Task PreviewDiff_ReturnsSameDiffShape_WithoutPersistingAnything()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var packsBeforeResponse = await client.GetAsync("/api/policies/packs");
        var packsBefore = await packsBeforeResponse.Content.ReadFromJsonAsync<List<PolicyPackSummaryResponse>>();

        var previewResponse = await PostYamlAsync(client, "/api/policies/packs/preview-diff", DiffTestPackYaml);
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var diff = await previewResponse.Content.ReadFromJsonAsync<List<PolicyRuleDiffEntry>>();

        Assert.Equal("Unchanged", diff!.Single(d => d.RuleId == "QD-DOTNET-SEC-001").ChangeType);
        Assert.Equal("Changed", diff.Single(d => d.RuleId == "QD-DOTNET-SEC-002").ChangeType);
        Assert.Equal("Added", diff.Single(d => d.RuleId == "QD-NEW-CUSTOM-RULE-001").ChangeType);

        var packsAfterResponse = await client.GetAsync("/api/policies/packs");
        var packsAfter = await packsAfterResponse.Content.ReadFromJsonAsync<List<PolicyPackSummaryResponse>>();
        Assert.Equal(packsBefore!.Count, packsAfter!.Count);
    }

    [Fact]
    public async Task PreviewDiff_WithInvalidYaml_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await PostYamlAsync(client, "/api/policies/packs/preview-diff", "not: [valid, yaml: structure");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PreviewDiff_ReviewerRole_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var response = await PostYamlAsync(client, "/api/policies/packs/preview-diff", DiffTestPackYaml);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
