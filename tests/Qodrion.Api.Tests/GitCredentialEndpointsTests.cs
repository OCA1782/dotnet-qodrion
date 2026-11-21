using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Qodrion.Api.Auth;
using Qodrion.Api.Git;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0155 — bu uç nokta için ilk test dosyası. Önceden `TenantGitCredential`
/// hiçbir host'a bağlı değildi: `Provider` yalnızca URL imzalama biçimini
/// belirliyordu, `GitCloneUrlBuilder` ise verilen `repoUrl`'ün host'u ne
/// olursa olsun token'ı oraya gömüyordu. Bu testler, artık zorunlu olan
/// `Host` alanının doğrulanmasını kapsar; host-eşleşmesinin asıl scan akışını
/// nasıl etkilediği `ScanEndpointsTests`'te ayrıca test edilir.
/// </summary>
public class GitCredentialEndpointsTests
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
    public async Task Create_WithoutHost_ReturnsBadRequest()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/settings/git-credentials",
            new CreateGitCredentialRequest("GitHub - acme", "GitHub", "", null, "ghp_token"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("https://github.com")]
    [InlineData("github.com/owner/repo")]
    [InlineData("gh user:pass@github.com")]
    [InlineData("not a host")]
    public async Task Create_WithInvalidHost_ReturnsBadRequest(string invalidHost)
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/settings/git-credentials",
            new CreateGitCredentialRequest("GitHub - acme", "GitHub", invalidHost, null, "ghp_token"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_NormalizesHostToLowercase_AndNeverReturnsToken()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/settings/git-credentials",
            new CreateGitCredentialRequest("GitHub - acme", "GitHub", "GitHub.COM", null, "ghp_super_secret_token"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<GitCredentialResponse>();
        Assert.Equal("github.com", created!.Host);

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("ghp_super_secret_token", body);

        var listResponse = await client.GetAsync("/api/settings/git-credentials");
        var list = await listResponse.Content.ReadFromJsonAsync<List<GitCredentialResponse>>();
        var listed = Assert.Single(list!);
        Assert.Equal("github.com", listed.Host);
    }

    [Fact]
    public async Task Create_SelfHostedGenericProviderHost_IsAccepted()
    {
        // Generic provider, self-hosted Git sunucuları için (v6.1 §7 Faz 2
        // notu) bilinçli olarak herhangi bir hostname'e izin verir — yalnızca
        // "bu credential bu TEK host'a bağlı" kuralı zorunludur, hangi
        // host olduğu değil.
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await client.PostAsJsonAsync("/api/settings/git-credentials",
            new CreateGitCredentialRequest("Self-hosted", "Generic", "git.ornek-sirket.internal", "svc-account", "token"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<GitCredentialResponse>();
        Assert.Equal("git.ornek-sirket.internal", created!.Host);
    }

    [Fact]
    public async Task Create_RequiresAdminOnly()
    {
        using var factory = new CustomWebApplicationFactory();
        var (client, adminToken) = await CreateClientWithAdminAsync(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await client.PostAsJsonAsync("/api/users", new Qodrion.Api.Users.CreateUserRequest("reviewer1", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("reviewer1", "Str0ngP@ssw0rd!"));
        var reviewerToken = (await loginResponse.Content.ReadFromJsonAsync<LoginResponse>())!.Token;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewerToken);
        var response = await client.PostAsJsonAsync("/api/settings/git-credentials",
            new CreateGitCredentialRequest("GitHub - acme", "GitHub", "github.com", null, "ghp_token"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
