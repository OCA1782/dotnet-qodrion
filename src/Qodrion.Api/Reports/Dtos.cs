namespace Qodrion.Api.Reports;

public record StartReportRequest(Guid ScanRunId, string Format);

public record ReportResponse(
    Guid Id,
    Guid ScanRunId,
    string Format,
    string Status,
    string? FailureReason,
    DateTime? GeneratedAtUtc,
    string TemplateVersion,
    DateTime CreatedAtUtc);
