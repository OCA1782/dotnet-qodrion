using System.Text.RegularExpressions;

namespace Qodrion.Worker.Git;

/// <summary>
/// QODR-0151 — `Qodrion.Api.Git.GitCloneUrlBuilder.Redact`'in Worker
/// tarafındaki eşdeğeri. Worker'ın Api'ye ProjectReference'ı yok
/// (QODR-0008/0012), bu yüzden bu küçük yardımcı kasıtlı olarak
/// kopyalanmıştır — git clone stderr/exception mesajlarında gömülü
/// bir token'ın (`https://<token>@host/...`) loglara sızmasını önler.
/// </summary>
public static class GitUrlRedactor
{
    private static readonly Regex CredentialPattern = new(@"https://[^@/\s]+@", RegexOptions.Compiled);

    public static string Redact(string text) => CredentialPattern.Replace(text, "https://***@");
}
