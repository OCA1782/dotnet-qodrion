namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0151 — bir tenant'ın uzak Git repo taraması için sakladığı
/// kimlik bilgisi (PAT/token). `TenantAiConfig` ile aynı şifreleme
/// deseni (`IDataProtector`, bkz. `GitCredentialResolver`), ama
/// tenant başına TEKİL DEĞİL — bir tenant birden fazla credential
/// tutabilir (ör. ayrı GitHub ve Bitbucket token'ları, veya farklı
/// organizasyonlar için birden fazla token). `EncryptedToken` düz
/// metin hiçbir zaman DB'ye yazılmaz veya API yanıtında geri dönmez.
/// </summary>
public class TenantGitCredential
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }

    public required string Name { get; set; }
    public GitProviderKind Provider { get; set; }

    /// <summary>
    /// QODR-0155 — bu credential'ın kullanılabileceği TEK host (ör.
    /// "github.com", self-hosted/Generic için "git.ornek-sirket.com").
    /// Önceden credential'lar hiçbir host'a bağlı değildi: `Provider` yalnızca
    /// URL imzalama biçimini belirliyordu (ör. GitHub stili `token@host`),
    /// `GitCloneUrlBuilder` ise VERİLEN `repoUrl`'ün host'unu ne olursa olsun
    /// kullanıp token'ı oraya gömüyordu — yetkili bir kullanıcı (Admin/
    /// Reviewer), GitHub için kaydedilmiş bir token'ı `GitUrl` alanına
    /// yazdığı KEYFİ bir host'a (ör. kendi kontrolündeki bir sunucu)
    /// yönlendirip token'ı dışarı sızdırabiliyordu. Eski (host'suz) satırlar
    /// NULL kalır ve `GitCredentialResolver` tarafından artık KULLANILAMAZ
    /// olarak reddedilir (rotasyon = sil + yeniden oluştur, zaten bu
    /// entity'nin tasarım deseni).
    /// </summary>
    public string? Host { get; set; }

    /// <summary>Bitbucket app-password kimlik doğrulaması için zorunlu; GitHub/Azure DevOps'ta genellikle null.</summary>
    public string? Username { get; set; }

    public required string EncryptedToken { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
