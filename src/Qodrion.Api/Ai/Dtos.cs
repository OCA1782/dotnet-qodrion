using System.ComponentModel.DataAnnotations;
namespace Qodrion.Api.Ai;

public record ExplainFindingRequest(Guid FindingId);

public record SuggestRemediationRequest(Guid FindingId);

public record GenerateReportNarrativeRequest(Guid ScanRunId);

public record GenerateModernizationRoadmapRequest(Guid ScanRunId);

public record AiCompletionResponse(Guid PromptRunId, string Text, string Status);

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
    string? ReviewNote);

public record ResolvePromptRunReviewRequest([property: StringLength(2000)] string? Note);

/// <summary>QODR-0109 — `HasApiKey` var, key'in kendisi asla döndürülmez.</summary>
public record TenantAiConfigResponse(string? Provider, string? Model, bool HasApiKey, DateTime? UpdatedAtUtc);

public record UpdateTenantAiConfigRequest([property: StringLength(100)] string Provider, [property: StringLength(4000)] string ApiKey, [property: StringLength(200)] string Model);
