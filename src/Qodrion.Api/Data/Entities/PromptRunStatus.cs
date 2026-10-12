namespace Qodrion.Api.Data.Entities;

/// <summary>v6.1 bölüm 1.1.1 — "Response Validator" kararı sonucu.</summary>
public enum PromptRunStatus
{
    Ok,
    NeedsReview,

    /// <summary>QODR-0148 — bir Admin/Approver'ın NeedsReview kaydını incelemiş olarak kapatmasıyla set edilir. Terminal bir durumdur.</summary>
    Reviewed,
}
