using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Projects;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class ProjectEndpointsTests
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

    /// <summary>QODR-0095 — see `UserEndpointsTests.SeedOtherTenantAdminAndLoginAsync` for the same pattern.</summary>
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
    public async Task Admin_CanCreateAndListProject()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Sample Project", tempDir.FullName, "Fintech", "High", ["bin", "obj"]));
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            var created = await createResponse.Content.ReadFromJsonAsync<ProjectResponse>();
            Assert.Equal("Sample Project", created!.Name);
            Assert.Null(created.TechStackJson);

            var listResponse = await client.GetAsync("/api/projects");
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var projects = await listResponse.Content.ReadFromJsonAsync<List<ProjectResponse>>();
            Assert.Contains(projects!, p => p.Name == "Sample Project");

            var detailResponse = await client.GetAsync($"/api/projects/{created.Id}");
            Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);

            var logsResponse = await client.GetAsync("/api/audit-logs?action=ProjectCreated");
            var logs = await logsResponse.Content.ReadFromJsonAsync<List<AuditLogResponse>>();
            Assert.Single(logs!);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task CreateProject_WithNonExistentPath_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Bad Project", @"C:\this\path\does\not\exist\qodrion", "Other", "Normal", null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Viewer_CanListButCannotCreateProject()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Viewer One", "viewer1", "Str0ngP@ssw0rd!", "Viewer"));
        var viewerLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("viewer1", "Str0ngP@ssw0rd!"));
        var viewerToken = (await viewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);

        var listResponse = await client.GetAsync("/api/projects");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var createResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Viewer Project", tempDir.FullName, "Other", "Low", null));
            Assert.Equal(HttpStatusCode.Forbidden, createResponse.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }

    [Fact]
    public async Task ListAndGetProject_DoNotLeakAnotherTenantsProjects()
    {
        // QODR-0095 — before this fix, GET /api/projects had no tenant
        // filter at all and GET /api/projects/{id} had no tenant check
        // (FindAsync(id) alone) — any authenticated user could list or
        // fetch any other tenant's projects.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-proj");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var tempDir = Directory.CreateTempSubdirectory("qodrion-test-");
        try
        {
            var otherCreateResponse = await client.PostAsJsonAsync("/api/projects",
                new CreateProjectRequest("Other Tenant Project", tempDir.FullName, "Other", "Low", null));
            var otherProject = await otherCreateResponse.Content.ReadFromJsonAsync<ProjectResponse>();

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var listResponse = await client.GetAsync("/api/projects");
            var projects = await listResponse.Content.ReadFromJsonAsync<List<ProjectResponse>>();
            Assert.DoesNotContain(projects!, p => p.Name == "Other Tenant Project");

            var detailResponse = await client.GetAsync($"/api/projects/{otherProject!.Id}");
            Assert.Equal(HttpStatusCode.NotFound, detailResponse.StatusCode);
        }
        finally
        {
            tempDir.Delete();
        }
    }
}
