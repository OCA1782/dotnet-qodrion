using System.Net.Http.Headers;
using System.Text.Json;

namespace Qodrion.Api.Ai;

/// <summary>Sağlayıcının "hesabınızdaki modeller" listesini döndürür (anahtarla doğrulanır).</summary>
public interface IAiModelCatalog
{
    Task<IReadOnlyList<RawAiModel>> ListAsync(string provider, string apiKey, CancellationToken cancellationToken = default);
}

/// <summary>Sağlayıcı yanıtı başarısız olduğunda (anahtar hatalı, yetki yok vb.) fırlatılır; mesaj kullanıcıya gösterilebilir.</summary>
public class AiModelCatalogException(string message) : Exception(message);

public class AiModelCatalog(HttpClient http) : IAiModelCatalog
{
    private const string OpenAiUrl = "https://api.openai.com/v1/models";
    private const string AnthropicUrl = "https://api.anthropic.com/v1/models?limit=1000";

    public async Task<IReadOnlyList<RawAiModel>> ListAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, provider == AiOptions.AnthropicProvider ? AnthropicUrl : OpenAiUrl);
        if (provider == AiOptions.AnthropicProvider)
        {
            request.Headers.Add("x-api-key", apiKey);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new AiModelCatalogException($"HTTP {(int)response.StatusCode}: {ExtractErrorMessage(body)}");
        }

        using var doc = JsonDocument.Parse(body);
        var result = new List<RawAiModel>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idProp) || idProp.GetString() is not { Length: > 0 } id)
                {
                    continue;
                }

                var display = item.TryGetProperty("display_name", out var dn) && dn.ValueKind == JsonValueKind.String ? dn.GetString() : null;
                DateTime? created = null;
                if (item.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt64(out var unix))
                {
                    created = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
                }
                else if (item.TryGetProperty("created_at", out var ca) && ca.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(ca.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                {
                    created = parsed;
                }

                result.Add(new RawAiModel(id, display, created));
            }
        }

        return result;
    }

    private static string ExtractErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message) && message.GetString() is { Length: > 0 } text)
                {
                    return text;
                }

                if (error.ValueKind == JsonValueKind.String && error.GetString() is { Length: > 0 } s)
                {
                    return s;
                }
            }
        }
        catch (JsonException)
        {
        }

        return body.Length > 200 ? body[..200] : body;
    }
}
