using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Findings;
using Xunit;

namespace Qodrion.Api.Tests;

public class FindingEndpointsTests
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

    /// <summary>
    /// QODR-0096 — `tenantId` her zaman çağıranın GERÇEK tenant'ı olmalı
    /// (kendi verisini görebilmesini test etmek için); başka bir tenant'ın
    /// verisini simüle etmek için `seedTenantRow: true` ile rastgele bir
    /// `tenantId` geçilir (o tenant henüz DB'de yok).
    /// </summary>
    private static async Task<(ScanRun scanRun, Finding critical, Finding low)> SeedScanWithFindingsAsync(
        CustomWebApplicationFactory factory, Guid tenantId, bool seedTenantRow = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        if (seedTenantRow)
        {
            db.Tenants.Add(new Tenant { Id = tenantId, Name = "OtherCo" });
        }

        var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var critical = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Hardcoded secret",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            EvidenceType = "regex-match",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
        };
        var low = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = scanRun.Id,
            RuleId = "QD-LEGACY-DEP-001",
            Title = "packages.config kullanımı",
            Category = FindingCategory.Legacy,
            Severity = FindingSeverity.Low,
            Confidence = FindingConfidence.Medium,
            FilePath = "packages.config",
            EvidenceType = "file-presence",
            AnalyzerName = "LegacyDotNetAnalyzer",
            AnalyzerVersion = "1.0.0",
        };

        db.AddRange(project, scanRun, critical, low);
        await db.SaveChangesAsync();

        return (scanRun, critical, low);
    }

    [Fact]
    public async Task ListFindings_FiltersBySeverity()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (scanRun, critical, low) = await SeedScanWithFindingsAsync(factory, tenantId);

        var response = await client.GetAsync($"/api/scans/{scanRun.Id}/findings?severity=Critical");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var findings = await response.Content.ReadFromJsonAsync<List<FindingResponse>>();
        var found = Assert.Single(findings!);
        Assert.Equal(critical.Id, found.Id);
        Assert.DoesNotContain(findings!, f => f.Id == low.Id);
    }

    [Fact]
    public async Task ListFindings_ForUnknownScan_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/scans/{Guid.NewGuid()}/findings");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ListFindings_ForAnotherTenantsScan_ReturnsNotFound()
    {
        // QODR-0096 — daha önce GET /api/scans/{scanId}/findings hiçbir
        // tenant kontrolü yapmıyordu, sadece scan'in var olduğunu.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (otherScanRun, _, _) = await SeedScanWithFindingsAsync(factory, Guid.NewGuid(), seedTenantRow: true);

        var response = await client.GetAsync($"/api/scans/{otherScanRun.Id}/findings");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ListFindings_WithInvalidSeverity_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (scanRun, _, _) = await SeedScanWithFindingsAsync(factory, tenantId);

        var response = await client.GetAsync($"/api/scans/{scanRun.Id}/findings?severity=NotARealSeverity");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetFinding_ReturnsDetail()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (_, critical, _) = await SeedScanWithFindingsAsync(factory, tenantId);

        var response = await client.GetAsync($"/api/findings/{critical.Id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var found = await response.Content.ReadFromJsonAsync<FindingResponse>();
        Assert.Equal("QD-DOTNET-SEC-001", found!.RuleId);
        Assert.Equal("Critical", found.Severity);
        Assert.Equal("Open", found.LifecycleStatus);
    }

    [Fact]
    public async Task GetFinding_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/findings/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetFinding_ForAnotherTenantsFinding_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (_, otherCritical, _) = await SeedScanWithFindingsAsync(factory, Guid.NewGuid(), seedTenantRow: true);

        var response = await client.GetAsync($"/api/findings/{otherCritical.Id}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ListFindings_WithoutToken_ReturnsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/scans/{Guid.NewGuid()}/findings");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetHeatmap_With250Findings_AggregatesAllOfThemRegardlessOfPageSize()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var project = new Project { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        db.AddRange(project, scanRun);

        const int securityCriticalCount = 220;
        const int legacyLowCount = 30;
        for (var i = 0; i < securityCriticalCount; i++)
        {
            db.Findings.Add(new Finding
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                RuleId = "QD-DOTNET-SEC-001",
                Title = "Hardcoded secret",
                Category = FindingCategory.Security,
                Severity = FindingSeverity.Critical,
                Confidence = FindingConfidence.High,
                FilePath = $"src/Settings{i}.cs",
                EvidenceType = "regex-match",
                AnalyzerName = "GitleaksSecretScanner",
                AnalyzerVersion = "1.0.0",
            });
        }
        for (var i = 0; i < legacyLowCount; i++)
        {
            db.Findings.Add(new Finding
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRun.Id,
                RuleId = "QD-LEGACY-DEP-001",
                Title = "packages.config kullanımı",
                Category = FindingCategory.Legacy,
                Severity = FindingSeverity.Low,
                Confidence = FindingConfidence.Medium,
                FilePath = $"packages{i}.config",
                EvidenceType = "file-presence",
                AnalyzerName = "LegacyDotNetAnalyzer",
                AnalyzerVersion = "1.0.0",
            });
        }
        await db.SaveChangesAsync();

        var response = await client.GetAsync($"/api/scans/{scanRun.Id}/findings/heatmap");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var cells = await response.Content.ReadFromJsonAsync<List<FindingsHeatmapCell>>();
        Assert.NotNull(cells);
        Assert.Equal(securityCriticalCount, cells!.Single(c => c.Category == "Security" && c.Severity == "Critical").Count);
        Assert.Equal(legacyLowCount, cells.Single(c => c.Category == "Legacy" && c.Severity == "Low").Count);
        Assert.Equal(securityCriticalCount + legacyLowCount, cells.Sum(c => c.Count));
    }

    [Fact]
    public async Task GetHeatmap_ForUnknownScan_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/scans/{Guid.NewGuid()}/findings/heatmap");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetHeatmap_ForAnotherTenantsScan_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var (otherScanRun, _, _) = await SeedScanWithFindingsAsync(factory, Guid.NewGuid(), seedTenantRow: true);

        var response = await client.GetAsync($"/api/scans/{otherScanRun.Id}/findings/heatmap");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetHeatmap_WithoutToken_ReturnsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/scans/{Guid.NewGuid()}/findings/heatmap");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
