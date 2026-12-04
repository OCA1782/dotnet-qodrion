using System.Diagnostics;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Git;
using Qodrion.Worker.Messaging;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0167 — Differential Scan Lite (v6.1 §6): Git çalışma kopyası ↔ HEAD. GERÇEK git deposu kullanılır.
/// Sahte `git` betiğiyle PATH değiştiren testlerle çakışmamak için aynı (paralel dışı) koleksiyondadır.
/// </summary>
[Collection("GitCloneExecutor")]
public class DifferentialScanTests
{
    private const string Secret = "var key = \"AKIAABCDEFGHIJKLMNOP\";";

    private static void Git(string dir, params string[] args)
    {
        var startInfo = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-c", "user.email=t@t.t", "-c", "user.name=t", "-c", "commit.gpgsign=false" }.Concat(args))
        {
            startInfo.ArgumentList.Add(a);
        }

        using var p = Process.Start(startInfo)!;
        p.StandardOutput.ReadToEnd();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)} başarısız: {err}");
    }

    /// <summary>HEAD'de a.cs ve b.cs (ikisinde de sır var) + ignore'lu klasör olan bir depo.</summary>
    private static string NewRepoWithCommit()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-diff-").FullName;
        Git(dir, "init", "-b", "main");
        File.WriteAllText(Path.Combine(dir, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir, "a.cs"), Secret);
        File.WriteAllText(Path.Combine(dir, "b.cs"), Secret);
        File.WriteAllText(Path.Combine(dir, ".gitignore"), "ignored/\n");
        Git(dir, "add", ".");
        Git(dir, "commit", "-m", "init");
        return dir;
    }

    private static void Cleanup(string dir)
    {
        // .git nesneleri salt-okunur olabilir (Windows); Linux'ta doğrudan silinir.
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(f, FileAttributes.Normal);
        }

        Directory.Delete(dir, recursive: true);
    }

    private static string Rel(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    [Fact]
    public async Task ChangedFiles_AreModifiedStagedAndUntracked_ButNotCommittedOrIgnored()
    {
        var dir = NewRepoWithCommit();
        try
        {
            File.AppendAllText(Path.Combine(dir, "a.cs"), "\n// değişti");                       // unstaged değişiklik
            File.WriteAllText(Path.Combine(dir, "staged.cs"), "class S {}");                    // staged yeni
            Git(dir, "add", "staged.cs");
            File.WriteAllText(Path.Combine(dir, "untracked.cs"), "class U {}");                 // izlenmeyen
            Directory.CreateDirectory(Path.Combine(dir, "ignored"));
            File.WriteAllText(Path.Combine(dir, "ignored", "x.cs"), "class X {}");              // .gitignore'da

            var relative = await GitWorkingCopyDiff.GetChangedRelativePathsAsync(dir, TimeSpan.FromSeconds(30), CancellationToken.None);
            var resolved = GitWorkingCopyDiff.ResolveChangedFiles(dir, null, relative).Select(f => Rel(dir, f)).OrderBy(x => x).ToList();

            Assert.Equal(["a.cs", "staged.cs", "untracked.cs"], resolved);
            Assert.DoesNotContain("b.cs", resolved);                 // değişmedi
            Assert.DoesNotContain("ignored/x.cs", resolved);         // .gitignore
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task ChangedFiles_HandleSpacesAndUnicodeInFileNames()
    {
        var dir = NewRepoWithCommit();
        try
        {
            File.WriteAllText(Path.Combine(dir, "çalışma dosyası.cs"), "class C {}");

            var relative = await GitWorkingCopyDiff.GetChangedRelativePathsAsync(dir, TimeSpan.FromSeconds(30), CancellationToken.None);
            var resolved = GitWorkingCopyDiff.ResolveChangedFiles(dir, null, relative).Select(f => Rel(dir, f)).ToList();

            Assert.Equal(["çalışma dosyası.cs"], resolved); // core.quotepath=off + NUL ayracı: kaçışlı/tırnaklı yol sorunu yok
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task CleanWorkingCopy_HasNoChangedFiles()
    {
        var dir = NewRepoWithCommit();
        try
        {
            var relative = await GitWorkingCopyDiff.GetChangedRelativePathsAsync(dir, TimeSpan.FromSeconds(30), CancellationToken.None);
            Assert.Empty(relative);
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task Monorepo_SubfolderScan_SeesOnlyItsOwnChanges_WithPathsRelativeToTheSubfolder()
    {
        var dir = NewRepoWithCommit();
        try
        {
            var sub = Path.Combine(dir, "services", "api");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, "Api.cs"), "class A {}");
            Git(dir, "add", ".");
            Git(dir, "commit", "-m", "sub");
            File.AppendAllText(Path.Combine(sub, "Api.cs"), "\n// x");
            File.AppendAllText(Path.Combine(dir, "a.cs"), "\n// kökte değişiklik"); // alt klasörün DIŞINDA

            var relative = await GitWorkingCopyDiff.GetChangedRelativePathsAsync(sub, TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.Equal(["Api.cs"], relative.ToArray());
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task RepositoryWithoutCommits_TreatsEveryFileAsNew()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-diff-nocommit-").FullName;
        try
        {
            Git(dir, "init", "-b", "main");
            File.WriteAllText(Path.Combine(dir, "one.cs"), "class O {}");

            var relative = await GitWorkingCopyDiff.GetChangedRelativePathsAsync(dir, TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.Equal(["one.cs"], relative.ToArray());
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task NotAGitRepository_FailsExplicitly_InsteadOfSilentlyScanningEverything()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-nogit-").FullName;
        try
        {
            var ex = await Assert.ThrowsAsync<GitDiffException>(() =>
                GitWorkingCopyDiff.GetChangedRelativePathsAsync(dir, TimeSpan.FromSeconds(30), CancellationToken.None));
            Assert.Contains("Git çalışma kopyası", ex.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---------------- ScanWorker.RunScanAsync entegrasyonu ----------------

    private static IReadOnlyList<IAnalyzer> Analyzers => [new GitleaksSecretScanner()];

    [Fact]
    public async Task DifferentialScan_AnalyzesOnlyChangedFiles_AndIsNotAHashBaseline()
    {
        var dir = NewRepoWithCommit();
        try
        {
            File.AppendAllText(Path.Combine(dir, "a.cs"), "\n// a değişti"); // yalnızca a.cs değişti; b.cs HEAD ile aynı (sır içerir)

            var execution = await ScanWorker.RunScanAsync(Analyzers,
                new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), dir, [], ScanMode: "Differential"), CancellationToken.None);

            Assert.True(execution.Orchestration.Supported);
            var finding = Assert.Single(execution.Orchestration.Findings);          // b.cs taranmadı → yalnızca a.cs bulgusu
            Assert.EndsWith("a.cs", finding.FilePath);
            Assert.Null(execution.FileHashes);                                       // referans noktası değil
            Assert.Empty(execution.SkippedFiles);                                    // eski bulgular taşınmaz
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task DifferentialScan_OnACleanWorkingCopy_FindsNothing()
    {
        var dir = NewRepoWithCommit();
        try
        {
            var execution = await ScanWorker.RunScanAsync(Analyzers,
                new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), dir, [], ScanMode: "differential"), CancellationToken.None); // büyük/küçük harf duyarsız

            Assert.True(execution.Orchestration.Supported);
            Assert.Empty(execution.Orchestration.Findings);
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task FullScan_StillFindsEveryFile_WhenModeIsFullOrMissing()
    {
        var dir = NewRepoWithCommit();
        try
        {
            File.AppendAllText(Path.Combine(dir, "a.cs"), "\n// a değişti");

            foreach (var mode in new string?[] { null, "Full" })
            {
                var execution = await ScanWorker.RunScanAsync(Analyzers,
                    new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), dir, [], ScanMode: mode), CancellationToken.None);
                Assert.Equal(2, execution.Orchestration.Findings.Count);              // a.cs + b.cs
                Assert.NotNull(execution.FileHashes);
            }
        }
        finally
        {
            Cleanup(dir);
        }
    }

    [Fact]
    public async Task DifferentialScan_OnANonGitFolder_FailsWithAClearReason()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-nogit-scan-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "Sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            File.WriteAllText(Path.Combine(dir, "a.cs"), Secret);

            var execution = await ScanWorker.RunScanAsync(Analyzers,
                new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), dir, [], ScanMode: "Differential"), CancellationToken.None);

            Assert.False(execution.Orchestration.Supported);
            Assert.Contains("Git çalışma kopyası", execution.Orchestration.Reason);
            Assert.Empty(execution.Orchestration.Findings);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
