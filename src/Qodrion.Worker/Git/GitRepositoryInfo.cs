namespace Qodrion.Worker.Git;

/// <summary>QODR-0171 — taranan kaynağın kimliği (v6.1 RepositorySnapshot.commit_sha/branch). Yalnızca OKUMA yapar.</summary>
public record RepositoryIdentity(string? CommitSha, string? Branch);

public static class GitRepositoryInfo
{
    /// <summary>
    /// Klasör bir Git deposunun (alt klasörü dahil) içindeyse HEAD commit SHA'sını ve dal adını döner; Git yoksa, depo değilse,
    /// henüz commit yoksa ya da zaman aşımı olursa ilgili alan null kalır. Scan'i ASLA bozmaz (best-effort kimlik bilgisi).
    /// </summary>
    public static async Task<RepositoryIdentity> TryGetAsync(string rootPath, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            var sha = await ReadAsync(rootPath, ["rev-parse", "--verify", "--quiet", "HEAD"], cts.Token);
            var branch = await ReadAsync(rootPath, ["symbolic-ref", "--quiet", "--short", "HEAD"], cts.Token); // detached HEAD'de çıkış kodu 1 → null
            return new RepositoryIdentity(sha, branch);
        }
        catch (GitDiffException)
        {
            return new RepositoryIdentity(null, null); // git yok/başlatılamadı: kimlik bilgisi opsiyonel, scan sürer
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new RepositoryIdentity(null, null); // yalnız bu sorgunun kendi zaman aşımı; dış iptal yukarı fırlar
        }
    }

    private static async Task<string?> ReadAsync(string rootPath, string[] args, CancellationToken cancellationToken)
    {
        var result = await GitWorkingCopyDiff.RunGitAsync(rootPath, args, cancellationToken, allowFailure: true);
        var text = result.StdOut.Trim();
        return result.ExitCode == 0 && text.Length > 0 ? text : null;
    }
}
