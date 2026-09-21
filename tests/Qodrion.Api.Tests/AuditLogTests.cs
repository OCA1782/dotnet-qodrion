using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Findings;
using Qodrion.Api.Projects;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class AuditLogTests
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

    [Fact]
    public async Task UserCreation_WritesAuditLogEntry()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));

        var logsResponse = await client.GetAsync("/api/audit-logs");
        Assert.Equal(HttpStatusCode.OK, logsResponse.StatusCode);

        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.Contains(logs!, l => l.Action == "UserCreated" && l.EntityType == "User");
        // first-admin-setup de kendi UserCreated event'ini yazar (actorId=null)
        Assert.Equal(2, logs!.Count(l => l.Action == "UserCreated"));
    }

    [Fact]
    public async Task Reviewer_CannotAccessAuditLogs()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        var reviewerLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("reviewer1", "Str0ngP@ssw0rd!"));
        var reviewerToken = (await reviewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var response = await client.GetAsync("/api/audit-logs");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RoleChange_WritesAuditLogEntry_WithActorId()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        var created = await createResponse.Content.ReadFromJsonAsync<UserResponse>();

        await client.PatchAsJsonAsync($"/api/users/{created!.Id}/role", new UpdateRoleRequest("Approver"));

        var logsResponse = await client.GetAsync("/api/audit-logs?action=UserRoleChanged");
        var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();

        var entry = Assert.Single(logs!);
        Assert.Equal("UserRoleChanged", entry.Action);
        Assert.NotNull(entry.ActorId);
    }

    [Fact]
    public async Task GetAuditLogs_DoesNotIncludeAnotherTenantsEntries()
    {
        // QODR-0098 — daha önce GET /api/audit-logs hiçbir tenant filtresi
        // yapmıyordu: herhangi bir Admin/Approver TÜM tenant'ların denetim
        // kaydını görebiliyordu.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-audit");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Other Tenant Reviewer", "other-reviewer", "Str0ngP@ssw0rd!", "Reviewer"));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var response = await client.GetAsync("/api/audit-logs?action=UserCreated");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var logs = await response.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
        Assert.DoesNotContain(logs!, l => l.MetadataJson != null && l.MetadataJson.Contains("other-reviewer"));
        // Yalnızca kendi tenant'ının first-admin-setup UserCreated kaydı görünür.
        Assert.Single(logs!);
    }

    [Fact]
    public async Task GetAuditLogs_FilteredByProjectId_OnlyReturnsProjectAndItsFindingEntries()
    {
        // QODR-0101 — projectId filtresi yalnızca Project (doğrudan) ve
        // Finding (ScanRun -> Project zinciriyle) entity type'larını
        // kapsar; User gibi tenant-seviyesi kayıtlar doğal olarak dışarıda
        // kalır (bkz. task dosyasındaki kapsam notu).
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDirA = Directory.CreateTempSubdirectory("qodrion-audit-a-");
        var tempDirB = Directory.CreateTempSubdirectory("qodrion-audit-b-");
        try
        {
            var projectAResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Project A", tempDirA.FullName, "Other", "Low", null));
            var projectA = await projectAResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            var projectBResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Project B", tempDirB.FullName, "Other", "Low", null));
            var projectB = await projectBResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            Guid findingId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
                var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectA!.Id, Status = ScanStatus.Completed };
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
                };
                db.AddRange(scanRun, finding);
                await db.SaveChangesAsync();
                findingId = finding.Id;
            }

            await client.PatchAsJsonAsync($"/api/findings/{findingId}/status",
                new UpdateFindingStatusRequest("InReview", null, null));

            var response = await client.GetAsync($"/api/audit-logs?projectId={projectA!.Id}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var logs = await response.Content.ReadFromJsonAsync<List<AuditLogResponse>>();

            Assert.Contains(logs!, l => l.Action == "ProjectCreated" && l.EntityId == projectA.Id.ToString());
            Assert.Contains(logs!, l => l.Action == "FindingStatusChanged" && l.EntityId == findingId.ToString());
            Assert.DoesNotContain(logs!, l => l.Action == "ProjectCreated" && l.EntityId == projectB!.Id.ToString());
            Assert.DoesNotContain(logs!, l => l.EntityType == "User");
        }
        finally
        {
            tempDirA.Delete();
            tempDirB.Delete();
        }
    }
}
