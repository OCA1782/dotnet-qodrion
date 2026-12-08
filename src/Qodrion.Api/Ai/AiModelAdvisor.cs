using System.Text.RegularExpressions;

namespace Qodrion.Api.Ai;

/// <summary>Sağlayıcının model listesinden gelen ham kayıt (fiyat bilgisi içermez).</summary>
public record RawAiModel(string Id, string? DisplayName, DateTime? CreatedUtc);

/// <summary>
/// Arayüzde gösterilen model seçeneği. <c>Tier</c>: Economy | Balanced | Performance | Premium | Unknown.
/// Etiket ve yorum, model adı ailesine göre GENEL bir değerlendirmedir; güncel fiyat/performans için sağlayıcının
/// fiyat sayfasına bakılmalıdır (sağlayıcı API'leri fiyat döndürmez).
/// </summary>
public record AiModelOption(string Id, string? DisplayName, string Tier, string TierLabel, string Comment, bool Recommended);

/// <summary>
/// Model listesini sohbet (chat) modelleriyle sınırlar, tarihli kopyaları eler ve her modele fiyat/performans sınıfı,
/// kısa bir yorum ve (varsa) "önerilen" işareti ekler. Tamamen ad-kalıbına dayalıdır; ağ erişimi yoktur.
/// </summary>
public static class AiModelAdvisor
{
    private static readonly string[] OpenAiNonChatMarkers =
        ["audio", "realtime", "transcribe", "tts", "image", "search", "instruct", "embedding", "moderation", "whisper", "dall-e", "davinci", "babbage", "computer-use"];

    private static readonly Regex DatedSnapshot = new(@"^(?<base>.+)-\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);
    private static readonly Regex OpenAiReasoning = new(@"^o\d", RegexOptions.Compiled);

    public static IReadOnlyList<AiModelOption> Advise(string provider, IEnumerable<RawAiModel> models)
    {
        var all = models.Where(m => !string.IsNullOrWhiteSpace(m.Id)).GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var ids = all.Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidates = all
            .Where(m => provider == AiOptions.OpenAiProvider ? IsOpenAiChatModel(m.Id) : true)
            // Tarihli kopya (ör. gpt-4o-2024-08-06), tarihsiz takma adı da listede varsa gösterilmez.
            .Where(m => !(DatedSnapshot.Match(m.Id) is { Success: true } d && ids.Contains(d.Groups["base"].Value)))
            .Select(m => (Model: m, Info: Classify(provider, m.Id)))
            .ToList();

        var recommendedId = candidates
            .Where(c => c.Info.Tier == "Balanced")
            .OrderByDescending(c => c.Model.CreatedUtc ?? DateTime.MinValue)
            .Select(c => c.Model.Id)
            .FirstOrDefault();

        return candidates
            .OrderBy(c => TierOrder(c.Info.Tier))
            .ThenByDescending(c => c.Model.CreatedUtc ?? DateTime.MinValue)
            .ThenBy(c => c.Model.Id, StringComparer.OrdinalIgnoreCase)
            .Select(c => new AiModelOption(
                c.Model.Id, c.Model.DisplayName, c.Info.Tier, c.Info.Label, c.Info.Comment,
                string.Equals(c.Model.Id, recommendedId, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    public static (string Tier, string Label, string Comment) Classify(string provider, string modelId)
    {
        var id = modelId.ToLowerInvariant();

        if (provider == AiOptions.AnthropicProvider)
        {
            if (id.Contains("haiku"))
            {
                return ("Economy", "En uygun fiyatlı", "Anthropic ailesinin en hızlı ve en ucuz modeli. Sınıflandırma, kısa açıklama gibi basit/yoğun işler için uygundur; karmaşık analizde zayıf kalabilir.");
            }

            if (id.Contains("sonnet"))
            {
                return ("Balanced", "Dengeli (fiyat/performans)", "Çoğu iş için en iyi fiyat/performans dengesi. Bulgu açıklama ve remediation önerisi için genellikle yeterli ve makul maliyetlidir.");
            }

            if (id.Contains("opus"))
            {
                return ("Premium", "En pahalı / en yüksek performans", "Ailenin en güçlü ve en pahalı modeli; yavaş olabilir. Karmaşık, yüksek riskli analizlerde değer; rutin işler için gereksiz maliyet.");
            }

            return ("Unknown", "Değerlendirilemedi", "Bu model adı tanınmadı; fiyat ve performans için sağlayıcının sayfasına bakın.");
        }

        // OpenAI
        if (id.Contains("nano"))
        {
            return ("Economy", "En uygun fiyatlı", "Ailenin en ucuz ve en hızlı modeli. Basit ve yüksek hacimli işler için; derin analiz kalitesi sınırlıdır.");
        }

        if (id.Contains("mini"))
        {
            return ("Economy", "Uygun fiyatlı", "Düşük maliyetli ve hızlı; günlük açıklama/öneri işleri için çoğu zaman yeterli. Karmaşık durumlarda tam sürümün gerisinde kalır.");
        }

        if (id.StartsWith("gpt-3.5", StringComparison.Ordinal))
        {
            return ("Economy", "Uygun fiyatlı (eski nesil)", "Eski nesil ve ucuz; yeni modellere göre belirgin şekilde daha zayıf. Yeni kurulumlar için önerilmez.");
        }

        if (id.Contains("-pro") || id.EndsWith("pro", StringComparison.Ordinal))
        {
            return ("Premium", "En pahalı / en yüksek performans", "Ailenin en güçlü ve en pahalı sürümü; yavaş olabilir. Zor, yüksek riskli işler için; rutin kullanımda maliyeti yüksektir.");
        }

        if (OpenAiReasoning.IsMatch(id))
        {
            return ("Performance", "Yüksek performans (akıl yürütme)", "Adım adım akıl yürüten model: karmaşık analizlerde güçlü, ancak yavaş ve genel modellerden pahalıdır.");
        }

        if (id == "gpt-4" || id.StartsWith("gpt-4-", StringComparison.Ordinal))
        {
            return ("Premium", "Pahalı (eski nesil)", "Eski nesil; yeni modellere göre pahalı ve çoğu zaman daha yavaş. Yeni kurulumlar için genelde gpt-4o/gpt-5 ailesi tercih edilir.");
        }

        if (id.Contains("codex"))
        {
            return ("Balanced", "Dengeli (kod odaklı)", "Kod üretimi/incelemesine uyarlanmış model; remediation önerisi gibi kod ağırlıklı işlerde işe yarar.");
        }

        if (id.StartsWith("gpt-", StringComparison.Ordinal) || id.StartsWith("chatgpt-", StringComparison.Ordinal))
        {
            return ("Balanced", "Dengeli (genel amaçlı)", "Genel amaçlı ana model: kalite ve maliyet dengesi iyi. Çoğu Qodrion kullanımı (açıklama, öneri, rapor anlatısı) için uygun başlangıç noktası.");
        }

        return ("Unknown", "Değerlendirilemedi", "Bu model adı tanınmadı; fiyat ve performans için sağlayıcının sayfasına bakın.");
    }

    private static bool IsOpenAiChatModel(string id)
    {
        var lower = id.ToLowerInvariant();
        if (!(lower.StartsWith("gpt-", StringComparison.Ordinal) || lower.StartsWith("chatgpt-", StringComparison.Ordinal) || OpenAiReasoning.IsMatch(lower)))
        {
            return false;
        }

        return !OpenAiNonChatMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal));
    }

    private static int TierOrder(string tier) => tier switch
    {
        "Economy" => 0,
        "Balanced" => 1,
        "Performance" => 2,
        "Premium" => 3,
        _ => 4,
    };
}
