namespace Qodrion.Api.Data.Entities;

/// <summary>v6.1 bölüm 14 — Report Generation Job durum akışı.</summary>
public enum ReportStatus
{
    Queued,
    Generating,
    Completed,
    Failed,
}
