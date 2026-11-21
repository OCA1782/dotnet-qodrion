using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Ai;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class ModernizationRoadmapEndpointTests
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

    /// <summary>QODR-0155 — bkz. `AiEndpointsTests.GetTenantIdAsync` yorumu: seed, admin'in GERÇEK tenant'ını kullanmalı.</summary>
    private static async Task<Guid> GetTenantIdAsync(HttpClient client, string adminToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var response = await client.SendAsync(request);
        var me = await response.Content.ReadFromJsonAsync<MeResponse>();
        return me!.TenantId;
    }

    private static async Task<Guid> SeedScanRunAsync(
        CustomWebApplicationFactory factory, Guid tenantId, bool includeLegacyFinding)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };

        db.AddRange(project, scanRun);

        db.Findings.Add(new Finding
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
        });

        if (includeLegacyFinding)
        {
            db.Findings.Add(new Finding
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                RuleId = "QD-LEGACY-EOL-001",
                Title = "Proje, desteği sona ermiş bir .NET Framework alt sürümünü hedefliyor.",
                Category = FindingCategory.Legacy,
                Severity = FindingSeverity.Critical,
                Confidence = FindingConfidence.High,
                FilePath = "src/Legacy.csproj",
                EvidenceType = "regex-match",
                AnalyzerName = "LegacyDotNetAnalyzer",
                AnalyzerVersion = "1.0.0",
            });
        }

        await db.SaveChangesAsync();

        return scanRun.Id;
    }

    [Fact]
    public async Task GenerateModernizationRoadmap_WithLegacyFindings_ReturnsGroundedRoadmap()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory, await GetTenantIdAsync(client, adminToken), includeLegacyFinding: true);

        var response = await client.PostAsJsonAsync(
            "/api/ai/generate-modernization-roadmap", new GenerateModernizationRoadmapRequest(scanRunId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var completion = await response.Content.ReadFromJsonAsync<AiCompletionResponse>();
        Assert.Contains("QD-LEGACY-EOL-001", completion!.Text);
        Assert.Equal("Ok", completion.Status);

        var promptRunResponse = await client.GetAsync($"/api/ai/prompt-runs/{completion.PromptRunId}");
        var promptRun = await promptRunResponse.Content.ReadFromJsonAsync<PromptRunResponse>();
        Assert.Equal(PromptTemplateRegistry.ModernizationRoadmapTemplateId, promptRun!.TemplateId);
    }

    [Fact]
    public async Task GenerateModernizationRoadmap_WithoutLegacyFindings_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory, await GetTenantIdAsync(client, adminToken), includeLegacyFinding: false);

        var response = await client.PostAsJsonAsync(
            "/api/ai/generate-modernization-roadmap", new GenerateModernizationRoadmapRequest(scanRunId));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GenerateModernizationRoadmap_ForUnknownScanRun_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync(
            "/api/ai/generate-modernization-roadmap", new GenerateModernizationRoadmapRequest(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("Approver")]
    [InlineData("Viewer")]
    public async Task NonAdminOrReviewerRoles_ReturnsForbidden(string role)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await client.PostAsJsonAsync("/api/users",
            new Qodrion.Api.Users.CreateUserRequest(role.ToLowerInvariant() + "1", role.ToLowerInvariant() + "1", "Str0ngP@ssw0rd!", role));
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(role.ToLowerInvariant() + "1", "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);

        var scanRunId = await SeedScanRunAsync(factory, await GetTenantIdAsync(client, adminToken), includeLegacyFinding: true);

        var response = await client.PostAsJsonAsync(
            "/api/ai/generate-modernization-roadmap", new GenerateModernizationRoadmapRequest(scanRunId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
