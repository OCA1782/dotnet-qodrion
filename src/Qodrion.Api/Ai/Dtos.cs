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
    DateTime CreatedAtUtc);
