using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Git;

/// <summary>
/// QODR-0151 — `AiProviderResolver` ile aynı desen: sabit bir
/// `IDataProtector` purpose'u ile şifrele/çöz. `credentialId` null ise
/// (public repo) girdi URL'si olduğu gibi döner — kimlik doğrulama
/// gerekmez.
/// </summary>
public class GitCredentialResolver(QodrionDbContext db, IDataProtectionProvider dataProtectionProvider)
{
    public const string DataProtectionPurpose = "Qodrion.TenantGitCredential.Token";

    public enum ResolveStatus
    {
        Ok,
        CredentialNotFound,

        /// <summary>
        /// QODR-0155 — credential, `repoUrl`'ün host'u için kayıtlı DEĞİL
        /// (veya `QODR-0155`'ten ÖNCE oluşturulmuş, `Host`'u null bir
        /// "eski" satır). Eskiden bu kontrol hiç yoktu: bir GitHub token'ı,
        /// `GitUrl` alanına yazılan KEYFİ bir host'a gönderilebiliyordu.
        /// </summary>
        HostMismatch,
    }

    public async Task<(ResolveStatus Status, string? AuthenticatedUrl)> ResolveAuthenticatedUrlAsync(
        Guid tenantId, Guid? credentialId, string repoUrl, CancellationToken cancellationToken)
    {
        if (credentialId is null)
        {
            return (ResolveStatus.Ok, repoUrl);
        }

        var credential = await db.TenantGitCredentials
            .FirstOrDefaultAsync(c => c.Id == credentialId && c.TenantId == tenantId, cancellationToken);

        if (credential is null)
        {
            return (ResolveStatus.CredentialNotFound, null);
        }

        var targetHost = new Uri(repoUrl, UriKind.Absolute).Host;
        if (credential.Host is null || !string.Equals(credential.Host, targetHost, StringComparison.OrdinalIgnoreCase))
        {
            return (ResolveStatus.HostMismatch, null);
        }

        var protector = dataProtectionProvider.CreateProtector(DataProtectionPurpose);
        var token = protector.Unprotect(credential.EncryptedToken);
        var authenticatedUrl = GitCloneUrlBuilder.BuildAuthenticatedUrl(credential.Provider, repoUrl, credential.Username, token);

        return (ResolveStatus.Ok, authenticatedUrl);
    }
}
