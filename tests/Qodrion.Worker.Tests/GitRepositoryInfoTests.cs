using System.Diagnostics;
using Qodrion.Worker.Git;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0171 — taranan kaynağın Git kimliği (RepositorySnapshot.commit_sha/branch). GERÇEK git; PATH'i değiştiren testlerle çakışmaz.</summary>
[Collection("GitCloneExecutor")]
public class GitRepositoryInfoTests
{
    private static string Git(string dir, params string[] args)
    {
        var startInfo = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-c", "user.email=t@t.t", "-c", "user.name=t", "-c", "commit.gpgsign=false" }.Concat(args))
        {
            startInfo.ArgumentList.Add(a);
        }

        using var p = Process.Start(startInfo)!;
        var output = p.StandardOutput.ReadToEnd();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)} başarısız: {err}");
        return output.Trim();
    }

    private static async Task<RepositoryIdentity> GetAsync(string dir) =>
        await GitRepositoryInfo.TryGetAsync(dir, TimeSpan.FromSeconds(30), CancellationToken.None);

    private static void Cleanup(string dir)
    {
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(f, FileAttributes.Normal);
        }

        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task Reports_HeadCommitAndBranch_OfARepository_AndOfASubfolder()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-ident-").FullName;
        try
        {
            Git(dir, "init", "-b", "feature/x");
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            File.WriteAllText(Path.Combine(dir, "sub", "a.cs"), "class A {}");
            Git(dir, "add", ".");
            Git(dir, "commit", "-m", "init");
            var head = Git(dir, "rev-parse", "HEAD");

            var root = await GetAsync(dir);
            Assert.Equal(head, root.CommitSha);
            Assert.Equal("feature/x", root.Branch);

            var sub = await GetAsync(Path.Combine(dir, "sub")); // monorepo alt klasörü
            Assert.Equal(head, sub.CommitSha);
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task DetachedHead_HasCommitButNoBranch()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-ident-").FullName;
        try
        {
            Git(dir, "init", "-b", "main");
            File.WriteAllText(Path.Combine(dir, "a.cs"), "class A {}");
            Git(dir, "add", ".");
            Git(dir, "commit", "-m", "init");
            Git(dir, "checkout", "--detach");

            var identity = await GetAsync(dir);
            Assert.NotNull(identity.CommitSha);
            Assert.Null(identity.Branch);
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task RepositoryWithoutCommits_HasNoCommitSha()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-ident-").FullName;
        try
        {
            Git(dir, "init", "-b", "main");
            var identity = await GetAsync(dir);
            Assert.Null(identity.CommitSha);
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task NonGitFolder_ReturnsNulls_WithoutThrowing()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-ident-").FullName;
        try
        {
            var identity = await GetAsync(dir);
            Assert.Null(identity.CommitSha);
            Assert.Null(identity.Branch);
        }
        finally
        {
            Cleanup(dir);
        }
    }
}
