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

    private static async Task<Finding> SeedFindingAsync(CustomWebApplicationFactory factory, Guid tenantId, FindingLifecycleStatus status)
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

        db.AddRange(project, scanRun, finding);
        await db.SaveChangesAsync();
        return finding;
    }

    [Fact]
    public async Task Admin_CanMoveOpenFindingToInReview_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.Open);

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
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.InReview);

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("AcceptedRisk", null, DateTime.UtcNow.AddDays(30)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // QODR-0174 — AcceptedRisk azami süre (v6.1: süreli risk kabulü; Governance:SuppressionMaxDays, varsayılan 90).
    [Theory]
    [InlineData(-1, "expiresAt must be in the future.")]
    [InlineData(91, "Accepted risk cannot exceed 90 days.")]
    [InlineData(3650, "Accepted risk cannot exceed 90 days.")]
    public async Task AcceptedRisk_WithPastOrTooLongExpiry_ReturnsBadRequestAndLeavesFindingUntouched(int days, string expectedMessage)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.InReview);
        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("AcceptedRisk", "Business decision", DateTime.UtcNow.AddDays(days)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expectedMessage, await response.Content.ReadAsStringAsync());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        Assert.Equal(FindingLifecycleStatus.InReview, (await db.Findings.FindAsync(finding.Id))!.LifecycleStatus);
        Assert.Empty(db.Suppressions.Where(s => s.FindingId == finding.Id));
        Assert.Empty(db.AuditLogs.Where(a => a.Action == "FindingStatusChanged" && a.EntityId == finding.Id.ToString()));
    }

    [Fact]
    public async Task AcceptedRisk_WithinNinetyDays_IsAccepted_AndAuditRecordsTheExpiry()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.InReview);
        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("AcceptedRisk", "Vendor fix planned", DateTime.UtcNow.AddDays(89)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        Assert.Single(db.Suppressions.Where(s => s.FindingId == finding.Id));
        var audit = Assert.Single(db.AuditLogs.Where(a => a.Action == "FindingStatusChanged" && a.EntityId == finding.Id.ToString()));
        Assert.Contains("\"ExpiresAt\":\"", audit.MetadataJson);
        Assert.Contains("\"To\":\"AcceptedRisk\"", audit.MetadataJson);
    }

    [Theory]
    [InlineData("AcceptedRisk")]
    [InlineData("Suppressed")]
    public async Task Admin_CannotAcceptRiskOrSuppress_ReturnsForbidden(string targetStatus)
    {
        // v6.1 §4: risk kabulü ve suppression yalnızca Approver rolünün yetkisidir.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.InReview);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest(targetStatus, "Business decision", DateTime.UtcNow.AddDays(30)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Suppressed_LongerThan90Days_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.InReview);

        var approverToken = await CreateUserAndLoginAsync(client, adminToken, "approver1", "Approver");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", approverToken);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("Suppressed", "Temporary business decision", DateTime.UtcNow.AddDays(120)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Approver_CanSuppressFinding_WithinNinetyDays_AndSuppressionRecordIsCreated()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);

        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.InReview);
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
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);

        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.InReview);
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
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);

        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.Open);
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
        var (client, adminToken, tenantId) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var finding = await SeedFindingAsync(factory, tenantId, FindingLifecycleStatus.Open);

        var response = await client.PatchAsJsonAsync($"/api/findings/{finding.Id}/status",
            new UpdateFindingStatusRequest("FalsePositive", null, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<FindingResponse>();
        Assert.Equal("FalsePositive", updated!.LifecycleStatus);
    }

    [Fact]
    public async Task ChangeStatus_ForAnotherTenantsFinding_ReturnsNotFound()
    {
        // QODR-0097 — daha önce tenant kontrolü yoktu: herhangi bir
        // Admin/Reviewer/Approver başka bir tenant'ın bulgusunun lifecycle
        // status'unu değiştirebiliyordu.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken, _) = await CreateClientWithAdminAsync(factory);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var otherTenant = new Tenant { Id = Guid.NewGuid(), Name = "OtherCo" };
        db.Tenants.Add(otherTenant);
        await db.SaveChangesAsync();

        var otherFinding = await SeedFindingAsync(factory, otherTenant.Id, FindingLifecycleStatus.Open);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var response = await client.PatchAsJsonAsync($"/api/findings/{otherFinding.Id}/status",
            new UpdateFindingStatusRequest("InReview", null, null));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SuppressionExpiryJob_ReopensExpiredSuppression()
    {
        using var factory = new CustomWebApplicationFactory();
        var finding = await SeedFindingAsync(factory, Guid.NewGuid(), FindingLifecycleStatus.Suppressed);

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
        var finding = await SeedFindingAsync(factory, Guid.NewGuid(), FindingLifecycleStatus.AcceptedRisk);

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
