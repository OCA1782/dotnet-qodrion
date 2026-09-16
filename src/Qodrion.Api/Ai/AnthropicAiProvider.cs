using System.Text;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;

namespace Qodrion.Api.Ai;

/// <summary>
/// QODR-0071 — `IAiProvider`'ın gerçek Anthropic (Claude) implementasyonu.
/// Yalnızca `Ai:Provider` config değeri `"Anthropic"` iken DI'da kayıtlı
/// olur (bkz. `Program.cs`); aksi halde `StubAiProvider` kullanılmaya
/// devam eder. Ham SDK/HTTP hatalarını burada yutmaz — çağıran katman
/// (`AiEndpoints`), sağlayıcıdan bağımsız tek bir yerde bunları
/// güvenli bir HTTP yanıtına çevirir (bkz. `AiEndpoints.TryCompleteAsync`).
/// </summary>
public class AnthropicAiProvider : IAiProvider
{
    private readonly AnthropicClient _client;
    private readonly string _model;

    public AnthropicAiProvider(IOptions<AiOptions> options)
    {
        var aiOptions = options.Value;

        if (string.IsNullOrWhiteSpace(aiOptions.AnthropicApiKey))
        {
            throw new InvalidOperationException(
                "Ai:AnthropicApiKey is required when Ai:Provider is \"Anthropic\". " +
                "Set it via an environment variable or user-secrets — never in a committed appsettings file.");
        }

        if (string.IsNullOrWhiteSpace(aiOptions.AnthropicModel))
        {
            throw new InvalidOperationException(
                "Ai:AnthropicModel is required when Ai:Provider is \"Anthropic\" (e.g. a current Claude model name/alias).");
        }

        _client = new AnthropicClient
        {
            ApiKey = aiOptions.AnthropicApiKey,
            Timeout = TimeSpan.FromSeconds(aiOptions.TimeoutSeconds),
        };
        _model = aiOptions.AnthropicModel;
    }

    public async Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default)
    {
        var parameters = new MessageCreateParams
        {
            MaxTokens = 1024,
            Messages = [new() { Role = Role.User, Content = prompt }],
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
