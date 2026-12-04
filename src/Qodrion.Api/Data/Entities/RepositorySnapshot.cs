namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0171 — v6.1 §13 <c>RepositorySnapshot</c> (id, project_id, commit_sha, branch, file_hash_index, artifact_ref):
/// bir scan'in baktığı kaynak durumunun KİMLİĞİ. Kaynak kodun kendisi saklanmaz (code no-storage).
/// <para>
/// Sapma (bilinçli): tam dosya→hash dizini büyük ve geçici (7 gün retention, QODR-0119) olduğundan
/// <see cref="ScanRun.FileHashesJson"/>'da kalır (incremental scan oradan okur); burada yalnızca dizinin
/// özeti (<see cref="FileCount"/> + <see cref="FileHashIndexSha256"/>) tutulur — kalıcıdır ve iki scan'in aynı
/// içerikte olup olmadığını dizini saklamadan karşılaştırır.
/// </para>
/// </summary>
public class RepositorySnapshot
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>HEAD commit SHA'sı; Git deposu değilse (yerel klasör) null.</summary>
    public string? CommitSha { get; set; }

    /// <summary>Dal adı; detached HEAD ya da Git yoksa null.</summary>
    public string? Branch { get; set; }

    /// <summary>Taranan dosya sayısı (dosya hash dizininin boyutu).</summary>
    public int? FileCount { get; set; }

    /// <summary>Sıralı (yol, hash) çiftlerinin SHA256'sı — dizinin parmak izi (küçük, kalıcı).</summary>
    public string? FileHashIndexSha256 { get; set; }

    /// <summary>v6.1 <c>artifact_ref</c>: kaynak arşivi saklanmadığından MVP'de hep null (rezerve).</summary>
    public string? ArtifactRef { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
