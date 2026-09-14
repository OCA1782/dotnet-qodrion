namespace Qodrion.Api.Ai;

/// <summary>
/// API key/dış servis gerektirmeyen, deterministic bir sahte AI
/// sağlayıcısı. Gerçek bir LLM'e bağlanmaz; verilen prompt'un ilk
/// birkaç satırını (genellikle context'teki RuleId/FindingId gibi
/// anahtar bilgileri içeren kısım) yansıtan sabit kalıplı bir metin
/// üretir — bu sayede <c>AiResponseValidator</c>'ın (QODR-0044)
/// "yanıt context'e bağlı kalmalı" kontrolü de doğal olarak sağlanır.
/// </summary>
public class StubAiProvider : IAiProvider
{
    public const string ModelName = "stub-v1";
    private const int SummaryLineCount = 6;

    public Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default)
    {
        var text = $"[stub-ai] Deterministic summary based on the provided context:\n{Summarize(prompt)}";
        var tokenCount = EstimateTokenCount(prompt);
        return Task.FromResult(new AiCompletionResult(text, ModelName, tokenCount));
    }

    private static string Summarize(string prompt)
    {
        var lines = prompt.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" ", lines.Take(SummaryLineCount));
    }

    private static int EstimateTokenCount(string prompt) => Math.Max(1, prompt.Length / 4);
}
