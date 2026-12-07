namespace Qodrion.Api.Data.Entities;

/// <summary>
/// v6.1 bölüm 1.1.1 "AI Audit Logger" — bir AI çağrısının denetim
/// kaydı. Tam prompt/response metni bilinçli olarak SAKLANMAZ (yalnızca
/// hash'ler) — bölüm 13'teki "Prompt metadata log: 90 gün; tam prompt
/// değil, template_id/context_hash/response_hash" ilkesiyle tutarlı.
/// Retention: 90 gün (bkz. QODR-0046).
/// </summary>
public class PromptRun
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    /// <summary>JSON dizi — bir çağrı birden fazla Finding'e referans verebilir.</summary>
    public required string FindingIdsJson { get; set; }

    public required string TemplateId { get; set; }
    public required string TemplateVersion { get; set; }
    public required string Model { get; set; }
    public int TokenCount { get; set; }
    public required string ContextHash { get; set; }
    public required string ResponseHash { get; set; }
    public bool RedactionApplied { get; set; }

    public PromptRunStatus Status { get; set; } = PromptRunStatus.Ok;

    /// <summary>QODR-0148 — NeedsReview'den Reviewed'e geçişin denetim izi. Yalnızca bu geçişte set edilir.</summary>
    /// <summary>NeedsReview'e düşme nedeni (doğrulayıcının gerekçesi); Ok kayıtlarda null.</summary>
    public string? ReviewReason { get; set; }

    public Guid? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? ReviewNote { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
