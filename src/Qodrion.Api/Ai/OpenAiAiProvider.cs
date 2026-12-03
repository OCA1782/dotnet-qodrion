using System.ClientModel;
using OpenAI;
using OpenAI.Chat;

namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0109 — `IAiProvider`'ın OpenAI implementasyonu. `AnthropicAiProvider`
/// ile aynı desen: constructor doğrudan `(apiKey, model)` alır, hem
/// global varsayılan sağlayıcı olarak hem `IAiProviderResolver`
/// tarafından bir tenant'ın kendi key'iyle anlık inşa edilebilir.
/// </summary>
public class OpenAiAiProvider : IAiProvider
{
    private readonly ChatClient _client;
    private readonly string _model;

    public OpenAiAiProvider(string apiKey, string model, string? baseUrl = null)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("OpenAI API key is required.");
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            throw new InvalidOperationException("OpenAI model is required (e.g. \"gpt-5\").");
        }

        // QODR-0160 — opsiyonel uç nokta (kurumsal gateway/proxy ve test için); null = resmi API.
        _client = string.IsNullOrWhiteSpace(baseUrl)
            ? new ChatClient(model, apiKey)
            : new ChatClient(model, new ApiKeyCredential(apiKey), new OpenAIClientOptions { Endpoint = new Uri(baseUrl) });
        _model = model;
    }

    public async Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default)
    {
        var completion = await _client.CompleteChatAsync([new UserChatMessage(prompt)], cancellationToken: cancellationToken);

        var text = string.Concat(completion.Value.Content.Select(part => part.Text));
        var tokenCount = completion.Value.Usage?.OutputTokenCount ?? EstimateTokenCount(text);

        return new AiCompletionResult(text, _model, tokenCount);
    }

    private static int EstimateTokenCount(string text) => Math.Max(1, text.Length / 4);
}
