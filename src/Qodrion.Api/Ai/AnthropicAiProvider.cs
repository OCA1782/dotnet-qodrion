using System.Text;
using Anthropic;
using Anthropic.Models.Messages;

namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0071 — `IAiProvider`'ın gerçek Anthropic (Claude) implementasyonu.
/// QODR-0109 — constructor artık `IOptions&lt;AiOptions&gt;` almaz, çünkü
/// bu sınıf artık iki bağlamda inşa edilir: (1) `Program.cs`'te global
/// varsayılan sağlayıcı olarak (değerler `AiOptions`'tan çıkarılır), (2)
/// `IAiProviderResolver` tarafından bir tenant'ın kendi (şifresi
/// çözülmüş) key/model'iyle anlık olarak. Ham SDK/HTTP hatalarını burada
/// yutmaz — çağıran katman (`AiEndpoints`), sağlayıcıdan bağımsız tek
/// bir yerde bunları güvenli bir HTTP yanıtına çevirir (bkz.
/// `AiEndpoints.TryCompleteAsync`).
/// </summary>
public class AnthropicAiProvider : IAiProvider
{
    private readonly AnthropicClient _client;
    private readonly string _model;

    public AnthropicAiProvider(string apiKey, string model, int timeoutSeconds = 30, string? baseUrl = null)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Anthropic API key is required.");
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            throw new InvalidOperationException("Anthropic model is required (e.g. a current Claude model name/alias).");
        }

        // QODR-0160 — opsiyonel uç nokta (kurumsal gateway/proxy ve test için); null = resmi API.
        _client = string.IsNullOrWhiteSpace(baseUrl)
            ? new AnthropicClient { ApiKey = apiKey, Timeout = TimeSpan.FromSeconds(timeoutSeconds) }
            : new AnthropicClient { ApiKey = apiKey, Timeout = TimeSpan.FromSeconds(timeoutSeconds), BaseUrl = baseUrl };
        _model = model;
    }

    public async Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default)
    {
        var parameters = new MessageCreateParams
        {
            MaxTokens = 1024,
            // Anthropic SDK 13: MessageParam artık bir birleşim (union); kullanıcı mesajı UserMessageParam ile verilir.
            Messages = [new UserMessageParam { Content = prompt }],
            Model = _model,
        };

        var message = await _client.Messages.Create(parameters);

        var text = ExtractText(message);
        var tokenCount = message.Usage is not null ? (int)message.Usage.OutputTokens : EstimateTokenCount(text);

        return new AiCompletionResult(text, _model, tokenCount);
    }

    private static string ExtractText(Message message)
    {
        var builder = new StringBuilder();
        foreach (var block in message.Content)
        {
            if (block.TryPickText(out var textBlock))
            {
                builder.Append(textBlock.Text);
            }
        }

        return builder.ToString();
    }

    private static int EstimateTokenCount(string text) => Math.Max(1, text.Length / 4);
}
