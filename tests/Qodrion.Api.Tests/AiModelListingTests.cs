using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Qodrion.Api.Ai;
using Qodrion.Api.Auth;
using Qodrion.Api.Users;
using Xunit;

namespace Qodrion.Api.Tests;

public class AiModelAdvisorTests
{
    private static RawAiModel M(string id, int day = 1) => new(id, null, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void OpenAi_KeepsOnlyChatModels_DropsDatedCopies_AndClassifiesByFamily()
    {
        var options = AiModelAdvisor.Advise(AiOptions.OpenAiProvider,
        [
            M("gpt-5"), M("gpt-5-2026-01-02"), M("gpt-5-mini"), M("gpt-5-nano"), M("gpt-5-pro"), M("o3"), M("o4-mini"),
            M("text-embedding-3-large"), M("whisper-1"), M("dall-e-3"), M("gpt-4o-audio-preview"), M("gpt-4o-realtime-preview"), M("tts-1"),
        ]);

        var ids = options.Select(o => o.Id).ToList();
        Assert.DoesNotContain("text-embedding-3-large", ids);
        Assert.DoesNotContain("whisper-1", ids);
        Assert.DoesNotContain("dall-e-3", ids);
        Assert.DoesNotContain("gpt-4o-audio-preview", ids);
        Assert.DoesNotContain("gpt-4o-realtime-preview", ids);
        Assert.DoesNotContain("tts-1", ids);
        Assert.DoesNotContain("gpt-5-2026-01-02", ids); // tarihsiz takma adı (gpt-5) var

        Assert.Equal("Economy", options.Single(o => o.Id == "gpt-5-nano").Tier);
        Assert.Equal("En uygun fiyatlı", options.Single(o => o.Id == "gpt-5-nano").TierLabel);
        Assert.Equal("Economy", options.Single(o => o.Id == "gpt-5-mini").Tier);
        Assert.Equal("Balanced", options.Single(o => o.Id == "gpt-5").Tier);
        Assert.Equal("Performance", options.Single(o => o.Id == "o3").Tier);
        Assert.Equal("Economy", options.Single(o => o.Id == "o4-mini").Tier); // "mini" önce eşleşir: ucuz akıl yürütme modeli
        Assert.Equal("Premium", options.Single(o => o.Id == "gpt-5-pro").Tier);
        Assert.All(options, o => Assert.False(string.IsNullOrWhiteSpace(o.Comment)));
    }

    [Fact]
    public void KeepsDatedSnapshot_WhenNoUndatedAliasExists()
    {
        var options = AiModelAdvisor.Advise(AiOptions.OpenAiProvider, [M("gpt-4o-2024-08-06")]);
        Assert.Single(options);
    }

    [Fact]
    public void Anthropic_ClassifiesHaikuSonnetOpus_AndRecommendsNewestBalanced()
    {
        var options = AiModelAdvisor.Advise(AiOptions.AnthropicProvider,
        [
            M("claude-haiku-5", 1), M("claude-sonnet-4", 2), M("claude-sonnet-5", 5), M("claude-opus-5", 4), M("claude-mystery", 3),
        ]);

        Assert.Equal("Economy", options.Single(o => o.Id == "claude-haiku-5").Tier);
        Assert.Equal("Premium", options.Single(o => o.Id == "claude-opus-5").Tier);
        Assert.Equal("Unknown", options.Single(o => o.Id == "claude-mystery").Tier);

        var recommended = options.Where(o => o.Recommended).ToList();
        Assert.Single(recommended);
        Assert.Equal("claude-sonnet-5", recommended[0].Id); // en yeni Dengeli model

        // Ucuzdan pahalıya sıralı: Economy → Balanced → Premium → Unknown
        Assert.Equal("claude-haiku-5", options[0].Id);
        Assert.Equal("claude-mystery", options[^1].Id);
    }
}

public class AiModelListingEndpointTests
{
    private sealed class FakeCatalog(Func<string, string, IReadOnlyList<RawAiModel>> list) : IAiModelCatalog
    {
        public List<(string Provider, string ApiKey)> Calls { get; } = [];

        public Task<IReadOnlyList<RawAiModel>> ListAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
        {
            Calls.Add((provider, apiKey));
            return Task.FromResult(list(provider, apiKey));
        }
    }

    private sealed class FailingCatalog : IAiModelCatalog
    {
        public Task<IReadOnlyList<RawAiModel>> ListAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
            => throw new AiModelCatalogException($"HTTP 401: Incorrect API key provided: {apiKey}");
    }

    private static async Task<HttpClient> AdminClientAsync(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        await client.PostAsJsonAsync("/api/setup/first-admin",
            new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"));
        var login = await loginResponse.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        return client;
    }

    private static WebApplicationFactory<Program> WithCatalog(IAiModelCatalog catalog) =>
        new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAiModelCatalog>();
                services.AddSingleton(catalog);
            }));

    [Fact]
    public async Task ListModels_WithTypedKey_ReturnsAnnotatedOptions_AndNeverEchoesKey()
    {
        var catalog = new FakeCatalog((_, _) => [new RawAiModel("gpt-5", null, null), new RawAiModel("gpt-5-mini", null, null), new RawAiModel("whisper-1", null, null)]);
        using var factory = WithCatalog(catalog);
        var client = await AdminClientAsync(factory);

        var response = await client.PostAsJsonAsync("/api/settings/ai-provider/models", new ListAiModelsRequest("OpenAI", "sk-secret-123"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sk-secret-123", body);
        var result = await response.Content.ReadFromJsonAsync<ListAiModelsResponse>();
        Assert.True(result!.Ok);
        Assert.Equal(["gpt-5-mini", "gpt-5"], result.Models.Select(m => m.Id)); // ucuzdan pahalıya; whisper elendi
        Assert.True(result.Models.Single(m => m.Id == "gpt-5").Recommended);
        Assert.Equal(("OpenAI", "sk-secret-123"), catalog.Calls.Single());
    }

    [Fact]
    public async Task ListModels_WithoutKeyOrSavedConfig_ExplainsAndDoesNotCallProvider()
    {
        var catalog = new FakeCatalog((_, _) => []);
        using var factory = WithCatalog(catalog);
        var client = await AdminClientAsync(factory);

        var result = await (await client.PostAsJsonAsync("/api/settings/ai-provider/models", new ListAiModelsRequest("OpenAI", null)))
            .Content.ReadFromJsonAsync<ListAiModelsResponse>();

        Assert.False(result!.Ok);
        Assert.Contains("API key", result.Message);
        Assert.Empty(catalog.Calls);
    }

    [Fact]
    public async Task ListModels_UsesSavedKey_OnlyForTheSavedProvider()
    {
        var catalog = new FakeCatalog((_, _) => [new RawAiModel("claude-sonnet-5", null, null)]);
        using var factory = WithCatalog(catalog);
        var client = await AdminClientAsync(factory);
        await client.PutAsJsonAsync("/api/settings/ai-provider", new UpdateTenantAiConfigRequest("Anthropic", "sk-ant-saved", "claude-sonnet-5"));

        var ok = await (await client.PostAsJsonAsync("/api/settings/ai-provider/models", new ListAiModelsRequest("Anthropic", null)))
            .Content.ReadFromJsonAsync<ListAiModelsResponse>();
        Assert.True(ok!.Ok);
        Assert.Equal(("Anthropic", "sk-ant-saved"), catalog.Calls.Single());

        // Formda başka sağlayıcı seçiliyken kayıtlı (Anthropic) anahtar OpenAI'ye gönderilmez.
        var mismatch = await (await client.PostAsJsonAsync("/api/settings/ai-provider/models", new ListAiModelsRequest("OpenAI", null)))
            .Content.ReadFromJsonAsync<ListAiModelsResponse>();
        Assert.False(mismatch!.Ok);
        Assert.Contains("Anthropic", mismatch.Message);
        Assert.Single(catalog.Calls);
    }

    [Fact]
    public async Task ListModels_WhenProviderRejectsKey_ReturnsNotOk_WithoutLeakingTheKey()
    {
        using var factory = WithCatalog(new FailingCatalog());
        var client = await AdminClientAsync(factory);

        var response = await client.PostAsJsonAsync("/api/settings/ai-provider/models", new ListAiModelsRequest("OpenAI", "sk-secret-123"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"ok\":false", body);
        Assert.Contains("HTTP 401", body);
        Assert.DoesNotContain("sk-secret-123", body);
    }

    [Fact]
    public async Task ListModels_RequiresAdmin()
    {
        using var factory = WithCatalog(new FakeCatalog((_, _) => []));
        var client = await AdminClientAsync(factory);
        await client.PostAsJsonAsync("/api/users", new CreateUserRequest("reviewer1", "reviewer1", "Str0ngP@ssw0rd!", "Reviewer"));
        var login = await (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("reviewer1", "Str0ngP@ssw0rd!")))
            .Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);

        var response = await client.PostAsJsonAsync("/api/settings/ai-provider/models", new ListAiModelsRequest("OpenAI", "sk-x"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
