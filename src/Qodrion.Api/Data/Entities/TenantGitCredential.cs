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

    /// <summary>Bitbucket app-password kimlik doğrulaması için zorunlu; GitHub/Azure DevOps'ta genellikle null.</summary>
    public string? Username { get; set; }

    public required string EncryptedToken { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
