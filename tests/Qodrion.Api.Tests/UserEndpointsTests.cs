using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class UserEndpointsTests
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

    /// <summary>
    /// QODR-0094 — `POST /api/setup/first-admin` can only ever succeed once
    /// (global `db.Users.AnyAsync()` gate), so a second tenant's admin is
    /// seeded directly via DbContext here (a real multi-tenant signup flow
    /// is QODR-0095's scope). Login itself needs no seam here — it's
    /// already tenant-agnostic (`Username` is globally unique).
    /// </summary>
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
    public async Task Admin_CanCreateAndListUsers()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var listResponse = await client.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var users = await listResponse.Content.ReadFromJsonAsync<List<UserResponse>>();
        Assert.Contains(users!, u => u.Username == "reviewer1" && u.Role == "Reviewer");
    }

    [Fact]
    public async Task NonAdmin_CannotAccessUserManagement()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer One", "reviewer2", "Str0ngP@ssw0rd!", "Reviewer"));

        var reviewerLogin = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("reviewer2", "Str0ngP@ssw0rd!"));
        var reviewerToken = (await reviewerLogin.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_GetsUnauthorized()
    {
        using var factory = new CustomWebApplicationFactory();
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DeactivatedUser_CannotLogin()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Reviewer Three", "reviewer3", "Str0ngP@ssw0rd!", "Reviewer"));
        var created = await createResponse.Content.ReadFromJsonAsync<UserResponse>();

        var statusResponse = await client.PatchAsJsonAsync($"/api/users/{created!.Id}/status",
            new UpdateStatusRequest("Inactive"));
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = null;
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("reviewer3", "Str0ngP@ssw0rd!"));

        Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);
    }

    [Fact]
    public async Task ListUsers_DoesNotIncludeAnotherTenantsUsers()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-1");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var response = await client.GetAsync("/api/users");
        var users = await response.Content.ReadFromJsonAsync<List<UserResponse>>();

        Assert.DoesNotContain(users!, u => u.Username == "other-admin-1");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var otherResponse = await client.GetAsync("/api/users");
        var otherUsers = await otherResponse.Content.ReadFromJsonAsync<List<UserResponse>>();

        Assert.DoesNotContain(otherUsers!, u => u.Username == "admin");
        Assert.Contains(otherUsers!, u => u.Username == "other-admin-1");
    }

    [Fact]
    public async Task CreateUser_AssignsCallingAdminsOwnTenant_NotSomeOtherTenant()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-2");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var createResponse = await client.PostAsJsonAsync("/api/users",
            new CreateUserRequest("Other Reviewer", "other-reviewer", "Str0ngP@ssw0rd!", "Reviewer"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        // The new user must land in the OTHER tenant, not the original admin's.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var listResponse = await client.GetAsync("/api/users");
        var users = await listResponse.Content.ReadFromJsonAsync<List<UserResponse>>();
        Assert.DoesNotContain(users!, u => u.Username == "other-reviewer");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var otherListResponse = await client.GetAsync("/api/users");
        var otherUsers = await otherListResponse.Content.ReadFromJsonAsync<List<UserResponse>>();
        Assert.Contains(otherUsers!, u => u.Username == "other-reviewer");
    }

    [Fact]
    public async Task Admin_CannotChangeRoleOrStatusOfAnotherTenantsUser()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-3");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);
        var meResponse = await client.GetAsync("/api/me");
        var otherAdminId = (await meResponse.Content.ReadFromJsonAsync<MeResponse>())!.Id;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var roleResponse = await client.PatchAsJsonAsync($"/api/users/{otherAdminId}/role", new UpdateRoleRequest("Viewer"));
        Assert.Equal(HttpStatusCode.NotFound, roleResponse.StatusCode);

        var statusResponse = await client.PatchAsJsonAsync($"/api/users/{otherAdminId}/status", new UpdateStatusRequest("Inactive"));
        Assert.Equal(HttpStatusCode.NotFound, statusResponse.StatusCode);
    }
}
