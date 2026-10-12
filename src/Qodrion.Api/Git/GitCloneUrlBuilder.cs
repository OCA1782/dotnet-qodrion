using System.Text.RegularExpressions;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Git;

/// <summary>
/// QODR-0151 — bir repo URL'sine, sağlayıcıya özgü kimlik doğrulama
/// bilgisini (PAT/token) gömen HTTPS clone URL'si üretir. Bu dosya,
/// decrypt edilmiş token'ın dokunduğu TEK yerdir — Worker'a mesaj
/// kuyruğu üzerinden zaten kimlik doğrulanmış URL geçirilir (bkz.
/// QODR-0151 plan notu: Worker'ın DB erişimi yok, bu yüzden credential
/// çözümlemesi burada, Api tarafında yapılmak zorunda).
/// </summary>
public static class GitCloneUrlBuilder
{
    private static readonly Regex CredentialPattern = new(@"https://[^@/\s]+@", RegexOptions.Compiled);

    public static string BuildAuthenticatedUrl(GitProviderKind provider, string repoUrl, string? username, string token)
    {
        var uri = new Uri(repoUrl, UriKind.Absolute);
        var hostAndPath = uri.Host + uri.PathAndQuery;

        var userInfo = provider switch
        {
            GitProviderKind.GitHub => Uri.EscapeDataString(token),
            GitProviderKind.Bitbucket => string.IsNullOrWhiteSpace(username)
                ? $"x-token-auth:{Uri.EscapeDataString(token)}"
                : $"{Uri.EscapeDataString(username)}:{Uri.EscapeDataString(token)}",
            GitProviderKind.AzureDevOps => $"{Uri.EscapeDataString(username ?? "pat")}:{Uri.EscapeDataString(token)}",
            GitProviderKind.Generic => string.IsNullOrWhiteSpace(username)
                ? Uri.EscapeDataString(token)
                : $"{Uri.EscapeDataString(username)}:{Uri.EscapeDataString(token)}",
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown Git provider."),
        };

        return $"{uri.Scheme}://{userInfo}@{hostAndPath}";
    }

    /// <summary>
    /// Kimlik doğrulanmış bir URL'nin (veya onu içeren herhangi bir
    /// metnin — ör. bir git CLI hata çıktısı) loglara/exception
    /// mesajlarına sızmasını önlemek için `user:pass@`/`token@`
    /// kısmını maskeler. Hem Api (resolver hataları) hem Worker (git
    /// clone stderr) tarafında, herhangi bir log/exception çağrısından
    /// ÖNCE uygulanmalıdır.
    /// </summary>
    public static string Redact(string text) => CredentialPattern.Replace(text, "https://***@");
}
