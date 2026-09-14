using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Findings;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class FindingLifecycleTests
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

    private static async Task<Finding> SeedFindingAsync(CustomWebApplicationFactory factory, FindingLifecycleStatus status)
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
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Hardcoded secret",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.High,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            EvidenceType = "regex-match",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
            LifecycleStatus = status,
        };

        db.AddRange(tenant, project, scanRun, finding);
        await db.SaveChangesAsync();
        return finding;
    }

    [Fact]
    public async Task Admin_CanMoveOpenFindingToInReview_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.Open);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("InReview", null, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<FindingResponse>();
        Assert.Equal("InReview", updated!.LifecycleStatus);

        var logsResponse = await client.GetAsync("/api/audit-logs?action=FindingStatusChanged");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(logs!, l => l.EntityId == finding.Id.ToString());
    }

    [Fact]
    public async Task AcceptedRisk_WithoutReason_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.InReview);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("AcceptedRisk", null, DateTime.UtcNow.AddDays(30)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Suppressed_LongerThan90Days_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.InReview);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("Suppressed", "Temporary business decision", DateTime.UtcNow.AddDays(120)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Approver_CanSuppressFinding_WithinNinetyDays_AndSuppressionRecordIsCreated()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.InReview);
        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("Suppressed", "Accepted for this quarter", DateTime.UtcNow.AddDays(60)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<FindingResponse>();
        Assert.Equal("Suppressed", updated!.LifecycleStatus);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var suppression = Assert.Single(db.Suppressions.Where(s => s.FindingId == finding.Id));
        Assert.Equal("Accepted for this quarter", suppression.Reason);
    }

    [Fact]
    public async Task Reviewer_CannotSuppressFinding_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.InReview);
        var reviewerToken = await CreateUserAndLoginAsync(client, adminToken, "reviewer1", "Reviewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("Suppressed", "Accepted for this quarter", DateTime.UtcNow.AddDays(60)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Viewer_CannotChangeFindingStatus_ReturnsForbidden()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);

        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.Open);
        var viewerToken = await CreateUserAndLoginAsync(client, adminToken, "viewer1", "Viewer");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("InReview", null, null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AnyStatus_CanMoveToFalsePositive()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.Open);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("FalsePositive", null, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<FindingResponse>();
        Assert.Equal("FalsePositive", updated!.LifecycleStatus);
    }

    [Fact]
    public async Task SuppressionExpiryJob_ReopensExpiredSuppression()
    {
        using var factory = new CustomWebApplicationFactory();
        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.Suppressed);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.Suppressions.Add(new Suppression
            {
                Id = Guid.NewGuid(),
                FindingId = finding.Id,
                Reason = "Expired suppression",
                ExpiresAt = DateTime.UtcNow.AddDays(-1),
                ApproverId = Guid.NewGuid(),
            });
            await db.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

            var reopenedCount = await SuppressionExpiryJob.RunOnceAsync(db, audit);
            Assert.Equal(1, reopenedCount);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var reloaded = await db.Findings.FindAsync(finding.Id);
            Assert.Equal(FindingLifecycleStatus.Reopened, reloaded!.LifecycleStatus);

            var logs = await db.AuditLogs.Where(l => l.EntityId == finding.Id.ToString()).ToListAsync();
            Assert.Contains(logs, l => l.Action == "FindingStatusChanged");
        }
    }

    [Fact]
    public async Task SuppressionExpiryJob_DoesNotReopenNonExpiredSuppression()
    {
        using var factory = new CustomWebApplicationFactory();
        var finding = await SeedFindingAsync(factory, FindingLifecycleStatus.AcceptedRisk);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.Suppressions.Add(new Suppression
            {
                Id = Guid.NewGuid(),
                FindingId = finding.Id,
                Reason = "Still valid",
                ExpiresAt = DateTime.UtcNow.AddDays(30),
                ApproverId = Guid.NewGuid(),
            });
            await db.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

            var reopenedCount = await SuppressionExpiryJob.RunOnceAsync(db, audit);
            Assert.Equal(0, reopenedCount);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            var reloaded = await db.Findings.FindAsync(finding.Id);
            Assert.Equal(FindingLifecycleStatus.AcceptedRisk, reloaded!.LifecycleStatus);
        }
    }
}
