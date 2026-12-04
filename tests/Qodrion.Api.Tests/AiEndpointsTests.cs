using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Ai;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class AiEndpointsTests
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

    /// <summary>
    /// QODR-0155 — çoğu test fixture'ı önceden Finding/ScanRun'ı admin'in
    /// KENDİ tenant'ından BAĞIMSIZ, yeni bir `Tenant` altında seed ediyordu;
    /// bu yalnızca AI endpoint'lerinin tenant kontrolü yapmadığı (bug)
    /// sürümde "tesadüfen" çalışıyordu. Artık gerçek tenant izolasyonu
    /// zorunlu olduğundan, happy-path testleri admin'in gerçek `TenantId`'si
    /// (`/api/me`'den) altında seed yapmalı.
    /// </summary>
    private static async Task<Guid> GetTenantIdAsync(HttpClient client, string adminToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var response = await client.SendAsync(request);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        return me!.TenantId;
    }

    private static async Task<string> CreateUserAndLoginAsync(HttpClient client, string adminToken, string username, string role)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await client.PostAsJsonAsync("/api/users", new CreateUserRequest(username, username, "Str0ngP@ssw0rd!", role));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(username, "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        return login!.Token;
    }

    private static async Task<(Guid scanRunId, Guid findingId)> SeedScanWithFindingAsync(CustomWebApplicationFactory factory, Guid tenantId)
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
            EvidenceType = "regex-match",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
            RemediationHint = "Move secret to a vault.",
        };
        var riskScore = new RiskScore { Id = Guid.NewGuid(), ScanRunId = scanRun.Id, OverallScore = 82, GateResult = GateResult.Block };

        db.AddRange(project, scanRun, finding, riskScore);
        await db.SaveChangesAsync();

        return (scanRun.Id, finding.Id);
    }

    [Fact]
    public async Task ExplainFinding_ReturnsGroundedTextAndCreatesOkPromptRun()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (_, findingId) = await SeedScanWithFindingAsync(factory, await GetTenantIdAsync(client, adminToken));

        var response = await client.PostAsJsonAsync("/api/ai/explain-finding", new ExplainFindingRequest(findingId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var completion = await response.Content.ReadFromJsonAsync<AiCompletionResponse>();
        Assert.Contains("QD-DOTNET-SEC-001", completion!.Text);
        Assert.Equal("Ok", completion.Status);

        var promptRunResponse = await client.GetAsync($"/api/ai/prompt-runs/{completion.PromptRunId}");
        Assert.Equal(HttpStatusCode.OK, promptRunResponse.StatusCode);
        var promptRun = await promptRunResponse.Content.ReadFromJsonAsync<PromptRunResponse>();
        Assert.Equal(PromptTemplateRegistry.ExplainFindingTemplateId, promptRun!.TemplateId);
        Assert.Equal("stub-v1", promptRun.Model);
        Assert.Equal("stub-v1", completion.Model);
        Assert.True(completion.IsStub); // QODR-0170: Stub sağlayıcı yanıtta açıkça işaretlenir (UI uyarı gösterir)
        Assert.True(promptRun.TokenCount > 0);
        Assert.False(string.IsNullOrWhiteSpace(promptRun.ContextHash));
        Assert.False(string.IsNullOrWhiteSpace(promptRun.ResponseHash));
    }

    [Fact]
    public async Task GenerateReportNarrative_FilePathContainsEmail_ResponseIsRedactedAndNeedsReview()
    {
        // FilePath is not passed through RedactionMiddleware in AiContextBuilder (unlike
        // Title/RemediationHint), so an email here reaches the prompt — and thus
        // StubAiProvider's echoed response — completely unredacted. This proves the new
        // QODR-0072 outbound response redaction is a genuine second layer, not just
        // observing an already-redacted string.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tenantId = await GetTenantIdAsync(client, adminToken);

        Guid scanRunId;
        using (var scope = factory.Services.CreateScope())
        {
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
                FilePath = "src/admin@example.com/Settings.cs",
                EvidenceType = "regex-match",
                AnalyzerName = "GitleaksSecretScanner",
                AnalyzerVersion = "1.0.0",
            };

            db.AddRange(project, scanRun, finding);
            await db.SaveChangesAsync();
            scanRunId = scanRun.Id;
        }

        var response = await client.PostAsJsonAsync("/api/ai/generate-report-narrative", new GenerateReportNarrativeRequest(scanRunId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var completion = await response.Content.ReadFromJsonAsync<AiCompletionResponse>();
        Assert.DoesNotContain("admin@example.com", completion!.Text);
        Assert.Contains("[REDACTED]", completion.Text);
        Assert.Equal("NeedsReview", completion.Status);

        var promptRunResponse = await client.GetAsync($"/api/ai/prompt-runs/{completion.PromptRunId}");
        var promptRun = await promptRunResponse.Content.ReadFromJsonAsync<PromptRunResponse>();
        Assert.True(promptRun!.RedactionApplied);
        Assert.Equal("NeedsReview", promptRun.Status);
    }

    [Fact]
    public async Task ExplainFinding_ForUnknownFinding_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/ai/explain-finding", new ExplainFindingRequest(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SuggestRemediation_RequiresAdminOrReviewer()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var (_, findingId) = await SeedScanWithFindingAsync(factory, await GetTenantIdAsync(client, adminToken));

        var viewerToken = await CreateUserAndLoginAsync(client, adminToken, "viewer1", "Viewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);

        var forbiddenResponse = await client.PostAsJsonAsync("/api/ai/suggest-remediation", new SuggestRemediationRequest(findingId));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var okResponse = await client.PostAsJsonAsync("/api/ai/suggest-remediation", new SuggestRemediationRequest(findingId));
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
    }

    [Fact]
    public async Task GenerateReportNarrative_CoversAllFindingsInScanRun()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (scanRunId, _) = await SeedScanWithFindingAsync(factory, await GetTenantIdAsync(client, adminToken));

        var response = await client.PostAsJsonAsync("/api/ai/generate-report-narrative", new GenerateReportNarrativeRequest(scanRunId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var completion = await response.Content.ReadFromJsonAsync<AiCompletionResponse>();
        Assert.Contains("QD-DOTNET-SEC-001", completion!.Text);
    }

    [Fact]
    public async Task GenerateReportNarrative_ForScanRunWithoutFindings_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tenantId = await GetTenantIdAsync(client, adminToken);

        Guid scanRunId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash" };
            var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id };
            db.AddRange(project, scanRun);
            await db.SaveChangesAsync();
            scanRunId = scanRun.Id;
        }

        var response = await client.PostAsJsonAsync("/api/ai/generate-report-narrative", new GenerateReportNarrativeRequest(scanRunId));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PromptRuns_GetAndMarkReview_RequireAdminOrApprover()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (_, findingId) = await SeedScanWithFindingAsync(factory, await GetTenantIdAsync(client, adminToken));
        var explainResponse = await client.PostAsJsonAsync("/api/ai/explain-finding", new ExplainFindingRequest(findingId));
        var completion = await explainResponse.Content.ReadFromJsonAsync<AiCompletionResponse>();

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var forbiddenGet = await client.GetAsync($"/api/ai/prompt-runs/{completion!.PromptRunId}");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenGet.StatusCode);

        var forbiddenMarkReview = await client.PostAsync($"/api/ai/prompt-runs/{completion.PromptRunId}/mark-review", null);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenMarkReview.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var markReviewResponse = await client.PostAsync($"/api/ai/prompt-runs/{completion.PromptRunId}/mark-review", null);
        Assert.Equal(HttpStatusCode.OK, markReviewResponse.StatusCode);
        var updated = await markReviewResponse.Content.ReadFromJsonAsync<PromptRunResponse>();
        Assert.Equal("NeedsReview", updated!.Status);
    }

    [Fact]
    public async Task PromptRuns_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/ai/prompt-runs/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ListPromptRuns_ReturnsNewestFirst_AndFiltersByTemplateIdAndStatus()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (scanRunId, findingId) = await SeedScanWithFindingAsync(factory, await GetTenantIdAsync(client, adminToken));

        var explainResponse = await client.PostAsJsonAsync("/api/ai/explain-finding", new ExplainFindingRequest(findingId));
        var explainCompletion = await explainResponse.Content.ReadFromJsonAsync<AiCompletionResponse>();

        var narrativeResponse = await client.PostAsJsonAsync(
            "/api/ai/generate-report-narrative", new GenerateReportNarrativeRequest(scanRunId));
        var narrativeCompletion = await narrativeResponse.Content.ReadFromJsonAsync<AiCompletionResponse>();

        var listResponse = await client.GetAsync("/api/ai/prompt-runs");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var all = await listResponse.Content.ReadFromJsonAsync<List<PromptRunResponse>>();
        Assert.Equal(2, all!.Count);
        // Newest first: narrative was created after explain.
        Assert.Equal(narrativeCompletion!.PromptRunId, all[0].Id);
        Assert.Equal(explainCompletion!.PromptRunId, all[1].Id);

        var filteredByTemplate = await client.GetAsync(
            $"/api/ai/prompt-runs?templateId={PromptTemplateRegistry.ExplainFindingTemplateId}");
        var filteredByTemplateResult = await filteredByTemplate.Content.ReadFromJsonAsync<List<PromptRunResponse>>();
        Assert.Equal(explainCompletion.PromptRunId, Assert.Single(filteredByTemplateResult!).Id);

        var filteredByStatus = await client.GetAsync("/api/ai/prompt-runs?status=Ok");
        var filteredByStatusResult = await filteredByStatus.Content.ReadFromJsonAsync<List<PromptRunResponse>>();
        Assert.Equal(2, filteredByStatusResult!.Count);
    }

    [Fact]
    public async Task ListPromptRuns_WithInvalidStatus_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync("/api/ai/prompt-runs?status=NotARealStatus");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ListPromptRuns_RequiresAdminOrApprover()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var forbiddenResponse = await client.GetAsync("/api/ai/prompt-runs");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var okResponse = await client.GetAsync("/api/ai/prompt-runs");
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
    }

    // QODR-0155 — AI endpoint'leri daha önce yalnızca Finding/ScanRun'ın VAR
    // OLUP OLMADIĞINI kontrol ediyordu, tenant'a bakmıyordu; aşağıdaki
    // testler bu beş uç noktanın artık tutarlı şekilde 404 döndüğünü
    // doğrular.
    private static async Task<(Guid scanRunId, Guid findingId)> SeedOtherTenantScanWithFindingAsync(
        CustomWebApplicationFactory factory, FindingCategory category = FindingCategory.Security)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = otherTenant.Id, Name = "OtherProject", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var finding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = category == FindingCategory.Legacy ? "QD-LEGACY-EOL-001" : "QD-DOTNET-SEC-001",
            Title = "Other tenant's finding.",
            Category = category,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Secret.cs",
            EvidenceType = "regex-match",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
        };

        db.AddRange(otherTenant, project, scanRun, finding);
        await db.SaveChangesAsync();

        return (scanRun.Id, finding.Id);
    }

    [Fact]
    public async Task ExplainFinding_ForAnotherTenantsFinding_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (_, otherFindingId) = await SeedOtherTenantScanWithFindingAsync(factory);

        var response = await client.PostAsJsonAsync("/api/ai/explain-finding", new ExplainFindingRequest(otherFindingId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SuggestRemediation_ForAnotherTenantsFinding_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (_, otherFindingId) = await SeedOtherTenantScanWithFindingAsync(factory);

        var response = await client.PostAsJsonAsync("/api/ai/suggest-remediation", new SuggestRemediationRequest(otherFindingId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GenerateReportNarrative_ForAnotherTenantsScanRun_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (otherScanRunId, _) = await SeedOtherTenantScanWithFindingAsync(factory);

        var response = await client.PostAsJsonAsync(
            "/api/ai/generate-report-narrative", new GenerateReportNarrativeRequest(otherScanRunId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GenerateModernizationRoadmap_ForAnotherTenantsScanRun_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (otherScanRunId, _) = await SeedOtherTenantScanWithFindingAsync(factory, FindingCategory.Legacy);

        var response = await client.PostAsJsonAsync(
            "/api/ai/generate-modernization-roadmap", new GenerateModernizationRoadmapRequest(otherScanRunId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PromptRuns_GetMarkReviewAndResolveReview_ForAnotherTenantsPromptRun_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        Guid otherPromptRunId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo" };
            var promptRun = new PromptRun
            {
                Id = Guid.NewGuid(),
                TenantId = otherTenant.Id,
                FindingIdsJson = "[]",
                TemplateId = "OtherTemplate",
                TemplateVersion = "1",
                Model = "stub-v1",
                ContextHash = "hash",
                ResponseHash = "hash",
                Status = PromptRunStatus.NeedsReview,
            };
            db.AddRange(otherTenant, promptRun);
            await db.SaveChangesAsync();
            otherPromptRunId = promptRun.Id;
        }

        var getResponse = await client.GetAsync($"/api/ai/prompt-runs/{otherPromptRunId}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);

        var markReviewResponse = await client.PostAsync($"/api/ai/prompt-runs/{otherPromptRunId}/mark-review", null);
        Assert.Equal(HttpStatusCode.NotFound, markReviewResponse.StatusCode);

        var resolveReviewResponse = await client.PostAsJsonAsync(
            $"/api/ai/prompt-runs/{otherPromptRunId}/resolve-review", new ResolvePromptRunReviewRequest(null));
        Assert.Equal(HttpStatusCode.NotFound, resolveReviewResponse.StatusCode);
    }

    [Fact]
    public async Task ListPromptRuns_DoesNotLeakAnotherTenantsPromptRuns()
    {
        // QODR-0094 note: the endpoint now resolves "the tenant" from the
        // caller's JWT claim (not db.Tenants.FirstAsync()), so this also
        // proves claim-based resolution genuinely works, not just that a
        // Where(TenantId==) filter exists.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (_, findingId) = await SeedScanWithFindingAsync(factory, await GetTenantIdAsync(client, adminToken));
        await client.PostAsJsonAsync("/api/ai/explain-finding", new ExplainFindingRequest(findingId));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo" };
            db.Tenants.Add(otherTenant);
            db.PromptRuns.Add(new PromptRun
            {
                Id = Guid.NewGuid(),
                TenantId = otherTenant.Id,
                FindingIdsJson = "[]",
                TemplateId = "OtherTemplate",
                TemplateVersion = "1",
                Model = "stub-v1",
                ContextHash = "hash",
                ResponseHash = "hash",
                CreatedAtUtc = DateTime.UtcNow.AddMinutes(1),
            });
            await db.SaveChangesAsync();
        }

        var listResponse = await client.GetAsync("/api/ai/prompt-runs");
        var results = await listResponse.Content.ReadFromJsonAsync<List<PromptRunResponse>>();

        Assert.DoesNotContain(results!, r => r.TemplateId == "OtherTemplate");
    }
}
