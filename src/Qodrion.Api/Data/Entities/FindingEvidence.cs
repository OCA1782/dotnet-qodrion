namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0171 — v6.1 §13 <c>FindingEvidence</c> (id, finding_id, evidence_type, location, snippet_hash,
/// redacted_snippet). "Tam source code saklanmaz": yalnızca konum, içerik hash'i ve (varsa) KIRPILMIŞ + redakte
/// edilmiş kısa bağlam tutulur. Raporlar ve AI bağlamı kanıtı buradan okur.
/// </summary>
public class FindingEvidence
{
    /// <summary>Redakte edilmiş bağlam için üst sınır (karakter); daha uzunu kırpılır.</summary>
    public const int MaxRedactedSnippetLength = 500;

    public Guid Id { get; set; }
    public Guid FindingId { get; set; }
    public Finding? Finding { get; set; }

    public required string EvidenceType { get; set; }

    /// <summary><c>dosya[:satırBaşı[-satırSonu]]</c> (göreli yol).</summary>
    public required string Location { get; set; }

    /// <summary>Kanıtın SHA256'sı (ör. Gitleaks'te sır değerinin hash'i); değer asla saklanmaz.</summary>
    public string? SnippetHash { get; set; }

    /// <summary>Redakte + kırpılmış kısa bağlam (en çok <see cref="MaxRedactedSnippetLength"/>); analizör sağlamadıysa null.</summary>
    public string? RedactedSnippet { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public static string FormatLocation(string filePath, int? lineStart, int? lineEnd) =>
        lineStart is null ? filePath
        : lineEnd is null || lineEnd == lineStart ? $"{filePath}:{lineStart}"
        : $"{filePath}:{lineStart}-{lineEnd}";

    public static string? Truncate(string? snippet) =>
        snippet is null ? null : snippet.Length <= MaxRedactedSnippetLength ? snippet : snippet[..MaxRedactedSnippetLength];
}
