namespace Qodrion.Api.Data.Entities;

/// <summary>v6.1 bölüm 11/14 — Dry-run → Output aşamaları.</summary>
public enum PatchRunStatus
{
    Queued,
    DryRunning,
    DryRunSucceeded,
    DryRunFailed,
    Failed,
}
