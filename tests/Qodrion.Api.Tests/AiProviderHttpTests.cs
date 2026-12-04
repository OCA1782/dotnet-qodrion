using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Qodrion.Api.Ai;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0160 — gerçek Anthropic/OpenAI sağlayıcıları, uç nokta geçersiz kılma
/// (baseUrl) sayesinde yerel, sahte bir HTTP sunucusuna karşı uçtan uca
/// çalıştırılır: istek gövdesi/başlıkları ve yanıt ayrıştırma doğrulanır.
/// Daha önce bu sınıflar yalnızca constructor doğrulamasıyla (CompleteAsync hiç
/// çalışmadan) test ediliyordu.
/// </summary>
public class AiProviderHttpTests
{
    private sealed record Captured(string Path, string Body, IHeaderDictionary Headers);

    private static async Task<(WebApplication App, string BaseUrl, List<Captured> Requests)> StartFakeAsync(string path, string responseJson)
    {
        var requests = new List<Captured>();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.MapPost(path, async (HttpContext context) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var headers = new HeaderDictionary();
            foreach (var header in context.Request.Headers)
            {
                headers[header.Key] = header.Value; // istek bitince orijinal sözlük geri dönüştürülür; kopyala
            }

            requests.Add(new Captured(context.Request.Path, await reader.ReadToEndAsync(), headers));
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(responseJson);
        });
        await app.StartAsync();
        var address = app.Urls.First();
        return (app, address, requests);
    }

    [Fact]
    public async Task Anthropic_CompleteAsync_SendsPromptAndParsesTextAndTokenUsage()
    {
        var (app, baseUrl, requests) = await StartFakeAsync("/v1/messages",
            """
            {"id":"msg_1","type":"message","role":"assistant","model":"claude-test",
             "content":[{"type":"text","text":"Merhaba "},{"type":"text","text":"dünya"}],
             "stop_reason":"end_turn","stop_sequence":null,
             "usage":{"input_tokens":3,"output_tokens":7}}
            """);
        await using var _ = app;

        var provider = new AnthropicAiProvider("sk-test", "claude-test", timeoutSeconds: 10, baseUrl: baseUrl);
        var result = await provider.CompleteAsync("selam prompt");

        Assert.Equal("Merhaba dünya", result.Text);
        Assert.Equal("claude-test", result.Model);
        Assert.Equal(7, result.TokenCount);
        var request = Assert.Single(requests);
        Assert.Contains("selam prompt", request.Body);
        Assert.Contains("claude-test", request.Body);
        // QODR-0170 — Anthropic SDK 13: API anahtarı artık `Authorization: Bearer` ile gönderilir (12.x'te `x-api-key` idi); yeni
        // `anthropic-version` başlığı da SDK tarafından eklenir. Gerçek Anthropic ile doğrulama anahtar gerektirir (bkz. QODR-0170 belgesi).
        Assert.Equal("Bearer sk-test", request.Headers.Authorization.ToString());
        Assert.False(string.IsNullOrWhiteSpace(request.Headers["anthropic-version"].ToString()));
    }

    [Fact]
    public async Task OpenAi_CompleteAsync_SendsPromptAndParsesTextAndTokenUsage()
    {
        var (app, baseUrl, requests) = await StartFakeAsync("/chat/completions",
            """
            {"id":"c1","object":"chat.completion","created":1,"model":"gpt-test",
             "choices":[{"index":0,"message":{"role":"assistant","content":"Selam dünya"},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":3,"completion_tokens":5,"total_tokens":8}}
            """);
        await using var _ = app;

        var provider = new OpenAiAiProvider("sk-test", "gpt-test", baseUrl);
        var result = await provider.CompleteAsync("selam prompt");

        Assert.Equal("Selam dünya", result.Text);
        Assert.Equal("gpt-test", result.Model);
        Assert.Equal(5, result.TokenCount);
        var request = Assert.Single(requests);
        Assert.Contains("selam prompt", request.Body);
        Assert.Equal("Bearer sk-test", request.Headers.Authorization.ToString());
    }

    [Fact]
    public async Task OpenAi_WithoutUsage_EstimatesTokenCountFromText()
    {
        var (app, baseUrl, _) = await StartFakeAsync("/chat/completions",
            """
            {"id":"c1","object":"chat.completion","created":1,"model":"gpt-test",
             "choices":[{"index":0,"message":{"role":"assistant","content":"abcdefgh"},"finish_reason":"stop"}]}
            """);
        await using var _ = app;

        var result = await new OpenAiAiProvider("sk-test", "gpt-test", baseUrl).CompleteAsync("p");

        Assert.Equal("abcdefgh", result.Text);
        Assert.Equal(2, result.TokenCount); // 8 karakter / 4
    }

    [Fact]
    public async Task Providers_PropagateHttpErrors_ToTheCaller()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.MapFallback(() => Results.Json(new { error = new { message = "kötü anahtar" } }, statusCode: 401));
        await app.StartAsync();
        var baseUrl = app.Urls.First();

        await Assert.ThrowsAnyAsync<Exception>(() => new OpenAiAiProvider("bad", "gpt-test", baseUrl).CompleteAsync("p"));
        await Assert.ThrowsAnyAsync<Exception>(() => new AnthropicAiProvider("bad", "claude-test", 10, baseUrl).CompleteAsync("p"));
    }
}
