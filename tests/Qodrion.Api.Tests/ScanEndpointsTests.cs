using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Git;
using Qodrion.Api.Projects;
using Qodrion.Api.Scans;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class ScanEndpointsTests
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

    private static async Task<ProjectResponse> CreateProjectAsync(HttpClient client, string path)
    {
        var response = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Sample Project", path, "Fintech", "High", null));
        return (await response.Content.ReadFromJsonAsync<ProjectResponse>())!;
    }

    [Fact]
    public async Task Admin_CanStartScan_AndScanRunIsQueued()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var scanResponse = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(tempDir.FullName));
            Assert.Equal(HttpStatusCode.Created, scanResponse.StatusCode);

            var scanRun = await scanResponse.Content.ReadFromJsonAsync<ScanRunResponse>();
            Assert.Equal(project.Id, scanRun!.ProjectId);
            Assert.Equal("Queued", scanRun.Status);
            Assert.Equal("Full", scanRun.Profile);

            var getResponse = await client.GetAsync($"/api/scans/{scanRun.Id}");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var fetched = await getResponse.Content.ReadFromJsonAsync<ScanRunResponse>();
            Assert.Equal(scanRun.Id, fetched!.Id);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_ForUnknownProject_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Guid.NewGuid()}/scans", new StartScanRequest(Directory.GetCurrentDirectory()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task StartScan_WithNonExistentPath_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(@"C:\this\path\does\not\exist\qodrion"));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithUnknownAnalyzerName_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(tempDir.FullName, EnabledAnalyzers: ["NotARealAnalyzer"]));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Theory]
    [InlineData(9)]
    [InlineData(3601)]
    public async Task StartScan_WithTimeoutOutsideAllowedRange_ReturnsBadRequest(int timeoutSeconds)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(tempDir.FullName, TimeoutSeconds: timeoutSeconds));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithKnownAnalyzersAndValidTimeout_Succeeds()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(tempDir.FullName, EnabledAnalyzers: ["GitleaksSecretScanner"], TimeoutSeconds: 120));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithIncrementalScanTrueAndNoPreviousBaseline_StillSucceeds()
    {
        // QODR-0117 — `IncrementalScan=true` iken hiçbir önceki scan'in
        // FileHashesJson'ı yoksa (ilk scan), sessizce tam taramaya düşer
        // (fail-open) — hata dönmemeli.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(tempDir.FullName, IncrementalScan: true));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task GetAvailableAnalyzers_ReturnsKnownAnalyzerNames()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync("/api/scans/available-analyzers");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var names = await response.Content.ReadFromJsonAsync<List<string>>();
        Assert.Equal(KnownAnalyzerNames.All, names);
    }

    [Fact]
    public async Task Viewer_CannotStartScan()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            await client.PostAsJsonAsync("/api/users",
                new CreateUserRequest("Viewer One", "viewer1", "Str0ngP@ssw0rd!", "Viewer"));
            var viewerLogin = await client.PostAsJsonAsync("/api/auth/login",
                new LoginRequest("viewer1", "Str0ngP@ssw0rd!"));
            var viewerToken = (await viewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(tempDir.FullName));

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task GetScan_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/scans/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ListProjectScans_ReturnsRunsInDescendingCreatedOrder()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var first = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(tempDir.FullName));
            var firstScan = await first.Content.ReadFromJsonAsync<ScanRunResponse>();

            var second = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(tempDir.FullName));
            var secondScan = await second.Content.ReadFromJsonAsync<ScanRunResponse>();

            var response = await client.GetAsync($"/api/projects/{project.Id}/scans");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var scans = await response.Content.ReadFromJsonAsync<List<ScanRunResponse>>();
            Assert.Equal(2, scans!.Count);
            // En son başlatılan scan ilk sırada (azalan CreatedAtUtc).
            Assert.Equal(secondScan!.Id, scans[0].Id);
            Assert.Equal(firstScan!.Id, scans[1].Id);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task ListProjectScans_ForProjectWithNoScans_ReturnsEmptyList()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.GetAsync($"/api/projects/{project.Id}/scans");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var scans = await response.Content.ReadFromJsonAsync<List<ScanRunResponse>>();
            Assert.Empty(scans!);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task ListProjectScans_ForUnknownProject_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync($"/api/projects/{Guid.NewGuid()}/scans");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetScan_ForAnotherTenantsScan_ReturnsNotFound()
    {
        // QODR-0096 — daha önce GET /api/scans/{scanId} hiçbir tenant
        // kontrolü yapmıyordu, sadece scan'in var olduğunu.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-scan");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var otherProject = await CreateProjectAsync(client, tempDir.FullName);
            var otherScanResponse = await client.PostAsJsonAsync(
                $"/api/projects/{otherProject.Id}/scans", new StartScanRequest(tempDir.FullName));
            var otherScan = await otherScanResponse.Content.ReadFromJsonAsync<ScanRunResponse>();

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var response = await client.GetAsync($"/api/scans/{otherScan!.Id}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

            var listResponse = await client.GetAsync($"/api/projects/{otherProject.Id}/scans");
            Assert.Equal(HttpStatusCode.NotFound, listResponse.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_ForAnotherTenantsProject_ReturnsNotFound()
    {
        // QODR-0097 — daha önce tenant kontrolü yoktu: herhangi bir
        // authenticated Admin/Reviewer başka bir tenant'ın projesi için
        // scan başlatabiliyordu.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-scan-mutation");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var otherProject = await CreateProjectAsync(client, tempDir.FullName);

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var response = await client.PostAsJsonAsync(
                $"/api/projects/{otherProject.Id}/scans", new StartScanRequest(tempDir.FullName));

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task CancelScan_WhileQueued_SetsCancelledStatus_AndAuditLogIsWritten()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);
            var scanResponse = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(tempDir.FullName));
            var scanRun = await scanResponse.Content.ReadFromJsonAsync<ScanRunResponse>();

            var cancelResponse = await client.PostAsync($"/api/scans/{scanRun!.Id}/cancel", null);
            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            var cancelled = await cancelResponse.Content.ReadFromJsonAsync<ScanRunResponse>();
            Assert.Equal("Cancelled", cancelled!.Status);
            Assert.NotNull(cancelled.FinishedAtUtc);

            var logsResponse = await client.GetAsync("/api/audit-logs?action=ScanCancelled");
            var logs = await logsResponse.Content.ReadFromJsonAsync<List<Qodrion.Api.Audit.AuditLogResponse>>();
            Assert.Contains(logs!, l => l.EntityId == scanRun.Id.ToString());
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task CancelScan_OnTerminalScan_ReturnsConflict()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);
            var scanResponse = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(tempDir.FullName));
            var scanRun = await scanResponse.Content.ReadFromJsonAsync<ScanRunResponse>();

            var firstCancel = await client.PostAsync($"/api/scans/{scanRun!.Id}/cancel", null);
            Assert.Equal(HttpStatusCode.OK, firstCancel.StatusCode);

            var secondCancel = await client.PostAsync($"/api/scans/{scanRun.Id}/cancel", null);
            Assert.Equal(HttpStatusCode.Conflict, secondCancel.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task CancelScan_ForUnknownId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsync($"/api/scans/{Guid.NewGuid()}/cancel", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CancelScan_ForAnotherTenantsScan_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-scan-cancel");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var otherProject = await CreateProjectAsync(client, tempDir.FullName);
            var otherScanResponse = await client.PostAsJsonAsync(
                $"/api/projects/{otherProject.Id}/scans", new StartScanRequest(tempDir.FullName));
            var otherScan = await otherScanResponse.Content.ReadFromJsonAsync<ScanRunResponse>();

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var response = await client.PostAsync($"/api/scans/{otherScan!.Id}/cancel", null);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    // QODR-0151 — uzak Git repo taraması: Path/GitUrl either/or doğrulaması.
    [Fact]
    public async Task StartScan_WithBothPathAndGitUrl_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(tempDir.FullName, GitUrl: "https://github.com/owner/repo.git"));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithNeitherPathNorGitUrl_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans", new StartScanRequest(Path: null));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithNonHttpsGitUrl_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(Path: null, GitUrl: "git@github.com:owner/repo.git"));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithPublicGitUrlAndNoCredential_Succeeds()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(Path: null, GitUrl: "https://github.com/owner/repo.git"));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithUnknownGitCredentialId_ReturnsNotFound()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(Path: null, GitUrl: "https://github.com/owner/repo.git", GitCredentialId: Guid.NewGuid()));

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    // QODR-0155 — bir credential yalnızca kaydedildiği host için
    // kullanılabilir (bkz. `TenantGitCredential.Host`); aksi halde token,
    // `GitUrl`'e yazılan KEYFİ bir host'a gömülebiliyordu.
    [Fact]
    public async Task StartScan_WithGitCredentialForDifferentHost_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createCredentialResponse = await client.PostAsJsonAsync("/api/settings/git-credentials",
            new CreateGitCredentialRequest("GitHub token", "GitHub", "github.com", null, "ghp_token"));
        var credential = await createCredentialResponse.Content.ReadFromJsonAsync<GitCredentialResponse>();

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            // Credential GitHub için kayıtlı, ama GitUrl farklı bir host'u gösteriyor.
            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(Path: null, GitUrl: "https://attacker-controlled.example.com/owner/repo.git",
                    GitCredentialId: credential!.Id));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task StartScan_WithGitCredentialForMatchingHost_Succeeds()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createCredentialResponse = await client.PostAsJsonAsync("/api/settings/git-credentials",
            new CreateGitCredentialRequest("GitHub token", "GitHub", "github.com", null, "ghp_token"));
        var credential = await createCredentialResponse.Content.ReadFromJsonAsync<GitCredentialResponse>();

        var tempDir = Directory.CreateTempSubdirectory("qodrion-scan-test-");
        try
        {
            var project = await CreateProjectAsync(client, tempDir.FullName);

            var response = await client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/scans",
                new StartScanRequest(Path: null, GitUrl: "https://github.com/owner/repo.git", GitCredentialId: credential!.Id));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }
}
