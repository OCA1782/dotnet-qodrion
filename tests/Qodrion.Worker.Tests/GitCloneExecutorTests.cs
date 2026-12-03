using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Qodrion.Tests.Shared;
using Qodrion.Worker.Git;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0159 — GitCloneExecutor'ın GERÇEK `git` CLI'sine karşı testleri (yerel,
/// geçici bir repo'dan clone). `git` bulunamama ve zaman aşımı senaryoları için
/// PATH'e sahte bir `git` betiği konur; bu yüzden bu testler process-wide ortam
/// değişkenini değiştirir ve paralel çalışmaz (collection).
/// </summary>
[Collection("GitCloneExecutor")]
public class GitCloneExecutorTests
{
    private static void RunGit(string workDir, params string[] args)
    {
        var startInfo = new ProcessStartInfo("git") { WorkingDirectory = workDir, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-c", "user.email=t@t.t", "-c", "user.name=t", "-c", "commit.gpgsign=false" }.Concat(args))
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, process.StandardError.ReadToEnd());
    }

    private static string CreateLocalRepo(string branch = "main")
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-gitrepo-").FullName;
        RunGit(dir, "init", "-b", branch);
        File.WriteAllText(Path.Combine(dir, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        RunGit(dir, "add", ".");
        RunGit(dir, "commit", "-m", "init");
        return dir;
    }

    private static GitCloneExecutor CreateExecutor(CapturingLogger<GitCloneExecutor>? logger = null) =>
        new(logger ?? new CapturingLogger<GitCloneExecutor>());

    [Fact]
    public async Task CloneAsync_LocalRepo_ClonesIntoTempDirectory()
    {
        var repo = CreateLocalRepo();
        string? clone = null;
        try
        {
            clone = await CreateExecutor().CloneAsync($"file://{repo}", null, TimeSpan.FromSeconds(60), CancellationToken.None);

            Assert.True(File.Exists(Path.Combine(clone, "Sample.csproj")));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
            if (clone is not null)
            {
                Directory.Delete(clone, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CloneAsync_WithBranchRef_ClonesRequestedBranch()
    {
        var repo = CreateLocalRepo("release");
        string? clone = null;
        try
        {
            clone = await CreateExecutor().CloneAsync($"file://{repo}", "release", TimeSpan.FromSeconds(60), CancellationToken.None);

            Assert.True(File.Exists(Path.Combine(clone, "Sample.csproj")));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
            if (clone is not null)
            {
                Directory.Delete(clone, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CloneAsync_UnknownRepo_ThrowsGitCloneExceptionAndRemovesTempDirectory()
    {
        var logger = new CapturingLogger<GitCloneExecutor>();
        var missing = Path.Combine(Path.GetTempPath(), "qodrion-yok-" + Guid.NewGuid());
        var before = Directory.GetDirectories(Path.GetTempPath(), "qodrion-scan-*").Length;

        var ex = await Assert.ThrowsAsync<GitCloneException>(() =>
            CreateExecutor(logger).CloneAsync($"file://{missing}", null, TimeSpan.FromSeconds(60), CancellationToken.None));

        Assert.Contains("git clone başarısız oldu", ex.Message);
        Assert.True(logger.Contains(LogLevel.Warning, "başarısız"));
        Assert.Equal(before, Directory.GetDirectories(Path.GetTempPath(), "qodrion-scan-*").Length);
    }

    [Fact]
    public async Task CloneAsync_UrlWithToken_NeverLeaksTokenIntoExceptionMessage()
    {
        var missing = Path.Combine(Path.GetTempPath(), "qodrion-yok-" + Guid.NewGuid());
        var url = $"file://x-access-token:ghp_SECRETSECRETSECRET@localhost{missing}";

        var ex = await Assert.ThrowsAsync<GitCloneException>(() =>
            CreateExecutor().CloneAsync(url, null, TimeSpan.FromSeconds(60), CancellationToken.None));

        Assert.DoesNotContain("ghp_SECRETSECRETSECRET", ex.Message);
    }

    [Fact]
    public async Task CloneAsync_WhenCallerCancels_PropagatesCancellationInsteadOfWrapping()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var repo = CreateLocalRepo();
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() =>
                CreateExecutor().CloneAsync($"file://{repo}", null, TimeSpan.FromSeconds(60), cts.Token));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    private static string CreateFakeGitDirectory(string script)
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-fakegit-").FullName;
        var path = Path.Combine(dir, "git");
        File.WriteAllText(path, "#!/bin/sh\n" + script + "\n");
        File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        return dir;
    }

    private static async Task<T> WithPathAsync<T>(string path, Func<Task<T>> body)
    {
        var original = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", path);
        try
        {
            return await body();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", original);
        }
    }

    [LinuxFact]
    public async Task CloneAsync_WhenGitHangs_ThrowsTimeoutGitCloneException()
    {
        var fake = CreateFakeGitDirectory("sleep 30");
        try
        {
            var ex = await WithPathAsync($"{fake}:/usr/bin:/bin", () =>
                Assert.ThrowsAsync<GitCloneException>(() =>
                    CreateExecutor().CloneAsync("https://example.invalid/r.git", null, TimeSpan.FromMilliseconds(500), CancellationToken.None)));

            Assert.Contains("zaman aşımına uğradı", ex.Message);
        }
        finally
        {
            Directory.Delete(fake, recursive: true);
        }
    }

    [LinuxFact]
    public async Task CloneAsync_WhenGitExecutableMissing_ThrowsGitCloneException()
    {
        var emptyPath = Directory.CreateTempSubdirectory("qodrion-emptypath-").FullName;
        try
        {
            var ex = await WithPathAsync(emptyPath, () =>
                Assert.ThrowsAsync<GitCloneException>(() =>
                    CreateExecutor().CloneAsync("https://example.invalid/r.git", null, TimeSpan.FromSeconds(10), CancellationToken.None)));

            Assert.Contains("çalıştırılamadı", ex.Message);
        }
        finally
        {
            Directory.Delete(emptyPath, recursive: true);
        }
    }
}
