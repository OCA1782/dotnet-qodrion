using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Reports;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class ReportEndpointsTests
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

    private static async Task<Guid> SeedScanRunAsync(CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();

        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed, FinishedAtUtc = DateTime.UtcNow };
        var finding = new Finding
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

        db.AddRange(tenant, project, scanRun, finding);
        await db.SaveChangesAsync();
        return scanRun.Id;
    }

    private static async Task<ReportResponse> PollUntilTerminalAsync(HttpClient client, Guid reportId)
    {
        for (var i = 0; i < 50; i++)
        {
            var response = await client.GetAsync($"/api/reports/{reportId}");
            var report = await response.Content.ReadFromJsonAsync<ReportResponse>();
            if (report!.Status is "Completed" or "Failed")
            {
                return report;
            }
            await Task.Delay(100);
        }

        throw new TimeoutException($"Report {reportId} did not reach a terminal state in time.");
    }

    [Fact]
    public async Task Admin_CanCreateReport_AndItEventuallyCompletes()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory);

        var createResponse = await client.PostAsJsonAsync("/api/reports", new StartReportRequest(scanRunId, "Markdown"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ReportResponse>();
        Assert.Equal("Queued", created!.Status);

        var finalReport = await PollUntilTerminalAsync(client, created.Id);
        Assert.Equal("Completed", finalReport.Status);
        Assert.NotNull(finalReport.GeneratedAtUtc);

        var listResponse = await client.GetAsync($"/api/scans/{scanRunId}/reports");
        var list = await listResponse.Content.ReadFromJsonAsync<List<ReportResponse>>();
        Assert.Contains(list!, r => r.Id == created.Id);

        var downloadResponse = await client.GetAsync($"/api/reports/{created.Id}/download");
        Assert.Equal(HttpStatusCode.OK, downloadResponse.StatusCode);
        Assert.Equal("text/markdown", downloadResponse.Content.Headers.ContentType!.MediaType);
        var bytes = await downloadResponse.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 0);
    }

    [Fact]
    public async Task Admin_CanCreatePdfReport_AndDownloadValidPdf()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory);

        var createResponse = await client.PostAsJsonAsync("/api/reports", new StartReportRequest(scanRunId, "Pdf"));
        var created = await createResponse.Content.ReadFromJsonAsync<ReportResponse>();

        var finalReport = await PollUntilTerminalAsync(client, created!.Id);
        Assert.Equal("Completed", finalReport.Status);

        var downloadResponse = await client.GetAsync($"/api/reports/{created.Id}/download");
        Assert.Equal("application/pdf", downloadResponse.Content.Headers.ContentType!.MediaType);
        var bytes = await downloadResponse.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 100);
        Assert.Equal("%PDF"u8.ToArray(), bytes.Take(4).ToArray());
    }

    [Fact]
    public async Task CreateReport_ForUnknownScanRun_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/reports", new StartReportRequest(Guid.NewGuid(), "Markdown"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateReport_WithInvalidFormat_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory);

        var response = await client.PostAsJsonAsync("/api/reports", new StartReportRequest(scanRunId, "Excel"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Viewer_CanListAndDownload_ButCannotCreateReport()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory);

        await client.PostAsJsonAsync("/api/users", new CreateUserRequest("Viewer One", "viewer1", "Str0ngP@ssw0rd!", "Viewer"));
        var viewerLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("viewer1", "Str0ngP@ssw0rd!"));
        var viewerToken = (await viewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        var createResponse = await client.PostAsJsonAsync("/api/reports", new StartReportRequest(scanRunId, "Markdown"));
        Assert.Equal(HttpStatusCode.Forbidden, createResponse.StatusCode);

        var listResponse = await client.GetAsync($"/api/scans/{scanRunId}/reports");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
    }

    [Fact]
    public async Task Download_WhenReportNotYetCompleted_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory);

        Guid reportId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var report = new Report { Id = Guid.NewGuid(), ScanRunId = scanRunId, Format = ReportFormat.Markdown, Status = ReportStatus.Queued };
            db.Reports.Add(report);
            await db.SaveChangesAsync();
            reportId = report.Id;
        }

        var response = await client.GetAsync($"/api/reports/{reportId}/download");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Report_WhenScanRunNoLongerExists_BecomesFailedWithReason()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        Guid reportId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var report = new Report { Id = Guid.NewGuid(), ScanRunId = Guid.NewGuid(), Format = ReportFormat.Markdown, Status = ReportStatus.Queued };
            db.Reports.Add(report);
            await db.SaveChangesAsync();
            reportId = report.Id;

            var queue = scope.ServiceProvider.GetRequiredService<ReportGenerationQueue>();
            await queue.EnqueueAsync(reportId);
        }

        var finalReport = await PollUntilTerminalAsync(client, reportId);
        Assert.Equal("Failed", finalReport.Status);
        Assert.NotNull(finalReport.FailureReason);
    }

    [Fact]
    public async Task Retry_OnFailedReport_MovesBackToQueued_AndEventuallyCompletes()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory);

        Guid reportId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var report = new Report
            {
                Id = Guid.NewGuid(),
                ScanRunId = scanRunId,
                Format = ReportFormat.Markdown,
                Status = ReportStatus.Failed,
                FailureReason = "Simulated failure",
            };
            db.Reports.Add(report);
            await db.SaveChangesAsync();
            reportId = report.Id;
        }

        var retryResponse = await client.PostAsync($"/api/reports/{reportId}/retry", null);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);

        var finalReport = await PollUntilTerminalAsync(client, reportId);
        Assert.Equal("Completed", finalReport.Status);
        Assert.Null(finalReport.FailureReason);
    }

    [Fact]
    public async Task Retry_OnNonFailedReport_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var scanRunId = await SeedScanRunAsync(factory);

        Guid reportId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var report = new Report { Id = Guid.NewGuid(), ScanRunId = scanRunId, Format = ReportFormat.Markdown, Status = ReportStatus.Completed };
            db.Reports.Add(report);
            await db.SaveChangesAsync();
            reportId = report.Id;
        }

        var response = await client.PostAsync($"/api/reports/{reportId}/retry", null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task GetReport_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/reports/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
