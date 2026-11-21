using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Qodrion.Api.Ai;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

public class AiProviderSelectionTests
{
    private static async Task<(HttpClient client, string adminToken)> CreateClientWithAdminAsync(WebApplicationFactory<Program> factory)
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

    private static async Task<Guid> SeedFindingAsync(WebApplicationFactory<Program> factory, Guid tenantId)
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
        };

        db.AddRange(project, scanRun, finding);
        await db.SaveChangesAsync();

        return finding.Id;
    }

    [Fact]
    public void DefaultConfiguration_RegistersStubProvider()
    {
        using var factory = new CustomWebApplicationFactory();
        using var scope = factory.Services.CreateScope();

        var provider = scope.ServiceProvider.GetRequiredService<IAiProvider>();

        Assert.IsType<StubAiProvider>(provider);
    }

    [Fact]
    public void AnthropicProviderConfigured_RegistersAnthropicProvider()
    {
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Ai:Provider"] = "Anthropic",
                    ["Ai:AnthropicApiKey"] = "test-key",
                    ["Ai:AnthropicModel"] = "test-model",
                });
            });
        });
        using var scope = factory.Services.CreateScope();

        var provider = scope.ServiceProvider.GetRequiredService<IAiProvider>();

        Assert.IsType<AnthropicAiProvider>(provider);
    }

    private class ThrowingAiProvider : IAiProvider
    {
        public Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("simulated provider failure — must never reach the HTTP response");
    }

    [Fact]
    public async Task ExplainFinding_ProviderThrows_ReturnsBadGatewayWithoutLeakingException()
    {
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAiProvider>();
                services.AddSingleton<IAiProvider, ThrowingAiProvider>();
            });
        });

        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var findingId = await SeedFindingAsync(factory, await GetTenantIdAsync(client, adminToken));

        var response = await client.PostAsJsonAsync("/api/ai/explain-finding", new ExplainFindingRequest(findingId));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain("simulated provider failure", body);
    }
}
