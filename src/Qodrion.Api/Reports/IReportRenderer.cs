using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Reports;

public interface IReportRenderer
{
    ReportFormat Format { get; }

    /// <summary>
    /// `model`'i `outputDirectory` altında bir dosyaya render eder (klasör
    /// yoksa oluşturulur) ve üretilen dosyanın tam yolunu döner.
    /// </summary>
    Task<string> RenderAsync(ReportContentModel model, string outputDirectory, CancellationToken cancellationToken = default);
}

internal static class ReportFileNaming
{
    public static string GetExtension(ReportFormat format) => format switch
    {
        ReportFormat.Markdown => "md",
        ReportFormat.Docx => "docx",
        ReportFormat.Pdf => "pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    public static string BuildFileName(ReportContentModel model, ReportFormat format) =>
        $"{model.ExecutiveSummary.ScanRunId}_{format}_{DateTime.UtcNow:yyyyMMddHHmmssfff}.{GetExtension(format)}";
}
