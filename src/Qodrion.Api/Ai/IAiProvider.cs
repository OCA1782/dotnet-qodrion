namespace Qodrion.Api.Ai;

public record AiCompletionResult(string Text, string Model, int TokenCount);

/// <summary>
/// v6.1 bölüm 1.1.1 — "Model Router" karşılığı. Tek bir sağlayıcı
/// arayüzü; DI'da hangi implementasyonun kayıtlı olduğuna göre
/// OpenAI/Claude/local model arasında geçiş soyutlanır. Bu sprintte
/// yalnızca <see cref="StubAiProvider"/> kayıtlıdır (bkz. QODR-0041/0042
/// mimari kararı — gerçek bir sağlayıcı entegrasyonu ayrı bir göreve
/// bırakıldı).
/// </summary>
public interface IAiProvider
{
    Task<AiCompletionResult> CompleteAsync(string prompt, CancellationToken cancellationToken = default);
}
