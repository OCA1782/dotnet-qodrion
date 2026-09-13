using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using Xunit;

namespace Qodrion.Api.Tests;

public class RiskEndpointsTests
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

    [Fact]
    public async Task GetRiskScore_ReturnsOverallScoreAndFactorBreakdown()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        Guid scanRunId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
            var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash", Criticality = ProjectCriticality.High };
            var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
            var riskScore = new RiskScore
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                OverallScore = 85,
                GateResult = GateResult.Block,
                FactorsJson = """{"SeverityFactor":100,"BusinessCriticalityFactor":75,"BlastRadiusFactor":100,"TestCoverageRiskFactor":0,"ConfidenceFactor":100}""",
            };

            db.AddRange(tenant, project, scanRun, riskScore);
            await db.SaveChangesAsync();
            scanRunId = scanRun.Id;
        }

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
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/scans/{Guid.NewGuid()}/risk-score");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
