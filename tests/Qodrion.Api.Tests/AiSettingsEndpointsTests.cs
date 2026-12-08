using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Ai;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class AiSettingsEndpointsTests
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
    public async Task TestAiProvider_WithoutKeyOrSavedConfig_ExplainsWithoutCallingAnyProvider()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/settings/ai-provider/test",
            new TestTenantAiConfigRequest("OpenAI", null, "gpt-5"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<TestTenantAiConfigResponse>();
        Assert.False(result!.Ok);
        Assert.Contains("API key", result.Message);
    }

    [Fact]
    public async Task TestAiProvider_WithUnsupportedProviderOrMissingModel_ReturnsNotOk_AndNeverEchoesKey()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var unsupported = await client.PostAsJsonAsync("/api/settings/ai-provider/test",
            new TestTenantAiConfigRequest("Foo", "sk-secret-123", "m"));
        var unsupportedBody = await unsupported.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, unsupported.StatusCode);
        Assert.Contains("\"ok\":false", unsupportedBody);
        Assert.DoesNotContain("sk-secret-123", unsupportedBody);

        var noModel = await client.PostAsJsonAsync("/api/settings/ai-provider/test",
            new TestTenantAiConfigRequest("OpenAI", "sk-secret-123", " "));
        var noModelBody = await noModel.Content.ReadAsStringAsync();
        Assert.Contains("\"ok\":false", noModelBody);
        Assert.DoesNotContain("sk-secret-123", noModelBody);
    }

    [Fact]
    public async Task TestAiProvider_RequiresAdmin()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await client.PostAsJsonAsync("/api/users", new CreateUserRequest("reviewer1", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("reviewer1", "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);

        var response = await client.PostAsJsonAsync("/api/settings/ai-provider/test",
            new TestTenantAiConfigRequest("OpenAI", "sk-x", "gpt-5"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetAiProvider_WithNoConfig_ReturnsHasApiKeyFalse()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.GetAsync("/api/settings/ai-provider");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var config = await response.Content.ReadFromJsonAsync<TenantAiConfigResponse>();
        Assert.False(config!.HasApiKey);
        Assert.Null(config.Provider);
    }

    [Fact]
    public async Task PutAiProvider_SavesConfig_AndNeverReturnsTheApiKey()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var putResponse = await client.PutAsJsonAsync("/api/settings/ai-provider",
            new UpdateTenantAiConfigRequest("Anthropic", "sk-ant-test-key", "claude-test-model"));
        Assert.Equal(HttpStatusCode.OK, putResponse.StatusCode);

        var putBody = await putResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sk-ant-test-key", putBody);

        var config = await putResponse.Content.ReadFromJsonAsync<TenantAiConfigResponse>();
        Assert.Equal("Anthropic", config!.Provider);
        Assert.Equal("claude-test-model", config.Model);
        Assert.True(config.HasApiKey);

        var getResponse = await client.GetAsync("/api/settings/ai-provider");
        var getBody = await getResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sk-ant-test-key", getBody);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var stored = await db.TenantAiConfigs.SingleAsync();
        Assert.DoesNotContain("sk-ant-test-key", stored.EncryptedApiKey);
    }

    [Fact]
    public async Task PutAiProvider_WithUnsupportedProvider_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PutAsJsonAsync("/api/settings/ai-provider",
            new UpdateTenantAiConfigRequest("Gemini", "some-key", "some-model"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutAiProvider_Twice_UpsertsRatherThanDuplicating()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PutAsJsonAsync("/api/settings/ai-provider",
            new UpdateTenantAiConfigRequest("Anthropic", "key-one", "model-one"));
        await client.PutAsJsonAsync("/api/settings/ai-provider",
            new UpdateTenantAiConfigRequest("OpenAI", "key-two", "model-two"));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
        var config = await db.TenantAiConfigs.SingleAsync();
        Assert.Equal("OpenAI", config.Provider);
        Assert.Equal("model-two", config.Model);
    }

    [Fact]
    public async Task DeleteAiProvider_RemovesConfig()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PutAsJsonAsync("/api/settings/ai-provider",
            new UpdateTenantAiConfigRequest("Anthropic", "key", "model"));

        var deleteResponse = await client.DeleteAsync("/api/settings/ai-provider");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        var getResponse = await client.GetAsync("/api/settings/ai-provider");
        var config = await getResponse.Content.ReadFromJsonAsync<TenantAiConfigResponse>();
        Assert.False(config!.HasApiKey);
    }

    [Fact]
    public async Task Reviewer_CannotAccessAiProviderSettings_ReturnsForbidden()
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
        var response = await client.GetAsync("/api/settings/ai-provider");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetAiProvider_DoesNotReturnAnotherTenantsConfig()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        await client.PutAsJsonAsync("/api/settings/ai-provider",
            new UpdateTenantAiConfigRequest("Anthropic", "own-key", "own-model"));

        var otherAdminToken = await SeedOtherTenantAdminAndLoginAsync(factory, "other-admin-ai");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherAdminToken);

        var response = await client.GetAsync("/api/settings/ai-provider");
        var config = await response.Content.ReadFromJsonAsync<TenantAiConfigResponse>();

        Assert.False(config!.HasApiKey);
    }
}
