using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Ai;

public record ExplainFindingRequest(Guid FindingId);

public record SuggestRemediationRequest(Guid FindingId);

public record GenerateReportNarrativeRequest(Guid ScanRunId);

public record GenerateModernizationRoadmapRequest(Guid ScanRunId);

/// <summary>
/// QODR-0170 — `Model` ve `IsStub`: yanıtı hangi sağlayıcının ürettiği açıkça belirtilir; `IsStub=true` ise metin GERÇEK bir yapay zekâ
/// değil, deterministik bir yer tutucudur (UI bunu görünür biçimde uyarır).
/// </summary>
public record AiCompletionResponse(Guid PromptRunId, string Text, string Status, string Model = "", bool IsStub = false);

public record PromptRunResponse(
    Guid Id,
    string TemplateId,
    string TemplateVersion,
    string Model,
    int TokenCount,
    string ContextHash,
    string ResponseHash,
    bool RedactionApplied,
    string Status,
    DateTime CreatedAtUtc,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAtUtc,
    string? ReviewNote,
    string? ReviewReason = null,
    Guid? ProjectId = null,
    string? ProjectName = null,
    Guid? ScanRunId = null,
    bool? ProjectArchived = null);

/// <summary>AI kaydının detay ekranı: kayıt + ilgili bulgular + incelemeyi kapatan kişinin adı.</summary>
public record PromptRunDetailResponse(
    PromptRunResponse Run,
    int FindingCount,
    IReadOnlyList<PromptRunFindingItem> Findings,
    string? ReviewedByName);

public record PromptRunFindingItem(Guid Id, string RuleId, string Title, string Severity, string Category, string FilePath, int? LineStart);

public record ResolvePromptRunReviewRequest([property: StringLength(2000)] string? Note);

/// <summary>QODR-0109 — `HasApiKey` var, key'in kendisi asla döndürülmez.</summary>
public record TenantAiConfigResponse(string? Provider, string? Model, bool HasApiKey, DateTime? UpdatedAtUtc);

public record TestTenantAiConfigRequest(
    [property: StringLength(100)] string? Provider, [property: StringLength(4000)] string? ApiKey, [property: StringLength(200)] string? Model);

public record TestTenantAiConfigResponse(bool Ok, string Message, string? Provider, string? Model, long LatencyMs);

public record ListAiModelsRequest([property: StringLength(100)] string? Provider, [property: StringLength(4000)] string? ApiKey);

/// <summary>`Tier`: Economy | Balanced | Performance | Premium | Unknown. Etiket/yorum model adı ailesine göre genel bir değerlendirmedir.</summary>
public record AiModelOptionResponse(string Id, string? DisplayName, string Tier, string TierLabel, string Comment, bool Recommended);

public record ListAiModelsResponse(bool Ok, string Message, IReadOnlyList<AiModelOptionResponse> Models);

public record UpdateTenantAiConfigRequest([property: StringLength(100)] string Provider, [property: StringLength(4000)] string ApiKey, [property: StringLength(200)] string Model);
