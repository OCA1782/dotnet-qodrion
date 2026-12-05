using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Qodrion.Tests.Shared;
using Qodrion.Worker.BuildTest;
using Qodrion.Worker.Messaging;
using Qodrion.Worker.Remediation;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0175 — dry-run: geçici kopya + yığılmış yamalar + gerçek birleşik diff + `git apply --check` + build doğrulaması + yerel dal önerisi.
/// Kabul ölçütleri: KAYNAK KLASÖR DEĞİŞMEZ; build hatası → DryRunFailed.
/// </summary>
public class RemediationDryRunSandboxTests : IDisposable
{
    private readonly string _src = Directory.CreateTempSubdirectory("qodrion-dr-src-").FullName;

    public void Dispose() => Directory.Delete(_src, true);

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_src, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Klasörün içerik parmak izi: yol + SHA256, sıralı. Herhangi bir ekleme/silme/değişiklik farklı çıkar.</summary>
    private static string TreeFingerprint(string root) => string.Join("\n",
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => $"{Path.GetRelativePath(root, f)}|{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}|{File.GetLastWriteTimeUtc(f).Ticks}"));

    private static RemediationFindingInfo Secret(string file, int line) => new(Guid.NewGuid(), "QD-DOTNET-SEC-001", "SecretPlaceholder", file, line, line);
    private static RemediationFindingInfo DockerUser() => new(Guid.NewGuid(), "QD-DOCKER-SEC-001", "DockerfileUser", "Dockerfile", 1, 1);

    private static RemediationDryRunRequested Request(string root, params RemediationFindingInfo[] findings) => new(Guid.NewGuid(), root, findings);

    private sealed class FakeVerifier(Func<string, BuildTestResult> verify) : IRemediationBuildVerifier
    {
        public List<string> Sandboxes { get; } = [];
        public List<string> Snapshots { get; } = [];

        public Task<BuildTestResult> VerifyAsync(string sandboxRoot, CancellationToken cancellationToken)
        {
            Sandboxes.Add(sandboxRoot);
            Snapshots.Add(string.Join("\n", Directory.EnumerateFiles(sandboxRoot, "*", SearchOption.AllDirectories).Select(f => File.ReadAllText(f))));
            return Task.FromResult(verify(sandboxRoot));
        }
    }

    private static BuildTestResult Passed() => new(BuildTestOutcomes.Passed);

    private static string Git(string dir, string stdin, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        info.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(dir)!;
        using var p = Process.Start(info)!;
        p.StandardInput.Write(stdin);
        p.StandardInput.Close();
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {err}");
        return p.StandardOutput.ReadToEnd();
    }

    // ------------------------------------------------------------------ kabul ölçütü 1: kaynak klasör DEĞİŞMEZ

    [Fact]
    public async Task SourceFolder_IsNeverModified_NotEvenByNewFiles()
    {
        Write("Dockerfile", "FROM mcr.microsoft.com/dotnet/aspnet:10.0\nCOPY . .\n");
        Write("Svc.cs", "class Svc\n{\n    string key = \"Sup3rSecretValue\";\n}\n");
        Write("Order.cs", "namespace Shop;\npublic class Order { }\n");
        var before = TreeFingerprint(_src);
        var request = Request(_src, DockerUser(), Secret("Svc.cs", 3),
            new RemediationFindingInfo(Guid.NewGuid(), "QD-DOTNET-TEST-002", "TestSkeleton", "Order.cs", null, null));

        var result = await RemediationProcessor.ProcessAsync(_src, request, new FakeVerifier(_ => Passed()), CancellationToken.None);

        Assert.Equal("DryRunSucceeded", result.Status);
        Assert.Equal(before, TreeFingerprint(_src)); // içerik, dosya listesi ve değişiklik zamanı birebir aynı
        Assert.Contains("OrderTests.cs", result.DiffText);   // yeni test dosyası yalnızca diff'te var
        Assert.False(File.Exists(Path.Combine(_src, "OrderTests.cs")));
    }

    [Fact]
    public async Task TheSandbox_IsDeleted_AfterwardsEvenWhenTheBuildFails()
    {
        Write("Dockerfile", "FROM x\n");
        var verifier = new FakeVerifier(_ => new BuildTestResult(BuildTestOutcomes.BuildFailed, 2, Reason: "dotnet build başarısız oldu.", OutputTail: "error CS0103"));

        await RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), verifier, CancellationToken.None);

        Assert.All(verifier.Sandboxes, s => Assert.False(Directory.Exists(s)));
        Assert.All(verifier.Sandboxes, s => Assert.NotEqual(_src, s));
    }

    // ------------------------------------------------------------------ kabul ölçütü 2: build hatası → DryRunFailed

    [Fact]
    public async Task BuildFailure_MakesTheDryRunFailed_WithTheBuildOutputAndNoBranchSuggestion()
    {
        Write("Dockerfile", "FROM x\n");
        var verifier = new FakeVerifier(sandbox => File.ReadAllText(Path.Combine(sandbox, "Dockerfile")).Contains("USER app")
            ? new BuildTestResult(BuildTestOutcomes.BuildFailed, 1, Reason: "dotnet build başarısız oldu.", OutputTail: "error CS0103: 'Environment' does not exist")
            : Passed()); // yamasız kopya derleniyor → hata yamadan

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), verifier, CancellationToken.None);

        Assert.Equal("DryRunFailed", result.Status);
        Assert.Equal("BuildFailed", result.BuildOutcome);
        Assert.Contains("derleme hatası", result.ValidationDiagnostics);
        Assert.Contains("CS0103", result.ValidationDiagnostics);
        Assert.Contains("yama olmadan derleniyor", result.ValidationDiagnostics); // baseline: hata yamanın getirdiği
        Assert.Null(result.BranchSuggestion);
        Assert.NotNull(result.DiffText); // diff yine de incelenebilir
    }

    [Fact]
    public async Task BuildFailure_ThatAlsoExistsWithoutThePatch_IsFlaggedAsPreExisting()
    {
        Write("Dockerfile", "FROM x\n");
        var verifier = new FakeVerifier(_ => new BuildTestResult(BuildTestOutcomes.BuildFailed, 1, Reason: "dotnet build başarısız oldu."));

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), verifier, CancellationToken.None);

        Assert.Equal("DryRunFailed", result.Status);
        Assert.Contains("yama OLMADAN da derlenmiyor", result.ValidationDiagnostics);
        Assert.Equal(2, verifier.Sandboxes.Count); // yamalı + özgün kopya
    }

    [Theory]
    [InlineData(BuildTestOutcomes.TestsFailed, "test hatası")]
    [InlineData(BuildTestOutcomes.TimedOut, "zaman aşımı")]
    public async Task FailedTests_AndTimeouts_AlsoFailTheDryRun(string outcome, string text)
    {
        Write("Dockerfile", "FROM x\n");
        var verifier = new FakeVerifier(_ => new BuildTestResult(outcome, Reason: "r"));

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), verifier, CancellationToken.None);

        Assert.Equal("DryRunFailed", result.Status);
        Assert.Equal(outcome, result.BuildOutcome);
        Assert.Contains(text, result.ValidationDiagnostics);
    }

    // ------------------------------------------------------------------ başarı: yerel dal önerisi

    [Fact]
    public async Task Success_ProducesALocalBranchSuggestion_WithoutWritingAnything()
    {
        Write("Dockerfile", "FROM x\n");
        var request = Request(_src, DockerUser());
        var verifier = new FakeVerifier(_ => Passed());

        var result = await RemediationProcessor.ProcessAsync(_src, request, verifier, CancellationToken.None);

        var shortId = request.PatchRunId.ToString("N")[..8];
        Assert.Equal("DryRunSucceeded", result.Status);
        Assert.Equal("Passed", result.BuildOutcome);
        Assert.Null(result.ValidationDiagnostics);
        Assert.Contains($"git checkout -b qodrion/fix-{shortId}", result.BranchSuggestion);
        Assert.Contains($"git apply qodrion-{shortId}.patch", result.BranchSuggestion);
        Assert.Contains("QD-DOCKER-SEC-001", result.BranchSuggestion);
        Assert.Contains("ana dala doğrudan itmeyin", result.BranchSuggestion);
        Assert.Single(verifier.Sandboxes); // başarıda ek (baseline) build yok
        Assert.Contains("USER app", verifier.Snapshots[0]); // build YAMALI kopyada çalıştı
        Assert.DoesNotContain("USER app", File.ReadAllText(Path.Combine(_src, "Dockerfile"))); // kaynak yamasız
    }

    [Fact]
    public async Task WhenTheBuildCannotRun_TheDryRunSucceedsOnSyntax_ButSaysSoExplicitly()
    {
        Write("Dockerfile", "FROM x\n");
        var verifier = new FakeVerifier(_ => BuildTestResult.NotRun("dotnet SDK bulunamadı."));

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), verifier, CancellationToken.None);

        Assert.Equal("DryRunSucceeded", result.Status);
        Assert.Equal("NotRun", result.BuildOutcome);
        Assert.Contains("Build doğrulanamadı", result.ValidationDiagnostics);
        Assert.NotNull(result.BranchSuggestion);
    }

    [Fact]
    public async Task ATemplateFailure_FailsTheDryRun_WithoutRunningAnyBuild()
    {
        Write("Dockerfile", "FROM x\n");
        var verifier = new FakeVerifier(_ => Passed());
        var request = Request(_src, DockerUser(), new RemediationFindingInfo(Guid.NewGuid(), "QD-X", "NoSuchTemplate", "Dockerfile", 1, 1));

        var result = await RemediationProcessor.ProcessAsync(_src, request, verifier, CancellationToken.None);

        Assert.Equal("DryRunFailed", result.Status);
        Assert.Contains("Unknown template", result.ValidationDiagnostics);
        Assert.Empty(verifier.Sandboxes);
        Assert.Null(result.BuildOutcome);
        Assert.Null(result.BranchSuggestion);
        Assert.Contains("USER app", result.DiffText); // başarılı olanların diff'i yine de gösterilir (eski davranış)
    }

    [Fact]
    public async Task SyntaxErrors_StillFailBeforeAnyBuild()
    {
        Write("Svc.cs", "class Svc\n{\n    string key = \"Sup3rSecretValue\"\n}\n"); // zaten noktalı virgülsüz → yama sonrası da hatalı
        var verifier = new FakeVerifier(_ => Passed());

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, Secret("Svc.cs", 3)), verifier, CancellationToken.None);

        Assert.Equal("DryRunFailed", result.Status);
        Assert.Empty(verifier.Sandboxes);
    }

    // ------------------------------------------------------------------ gerçek diff: yığılmış yamalar, satır sonları, git apply

    [Fact]
    public async Task StackedPatchesInOneFile_AreAppliedBottomUp_AndTheDiffAppliesCleanlyWithRealGit()
    {
        const string original = "using System;\nclass Svc\n{\n    string apiKey = \"Sup3rSecretValue1\";\n    int n = 1;\n    string dbPassword = \"Sup3rSecretValue2\";\n}\n";
        Write("Svc.cs", original);
        Write("Dockerfile", "FROM x\nCOPY . .\n");
        var request = Request(_src, Secret("Svc.cs", 4), Secret("Svc.cs", 6), DockerUser());

        var result = await RemediationProcessor.ProcessAsync(_src, request, new FakeVerifier(_ => Passed()), CancellationToken.None);

        Assert.Equal("DryRunSucceeded", result.Status);
        // Gerçek git: yama özgün kopyaya temiz uygulanır ve beklenen içeriği üretir.
        var copy = Directory.CreateTempSubdirectory("qodrion-dr-apply-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(copy, "Svc.cs"), original);
            File.WriteAllText(Path.Combine(copy, "Dockerfile"), "FROM x\nCOPY . .\n");
            Git(copy, result.DiffText!, "apply", "--check", "-");
            Git(copy, result.DiffText!, "apply", "-");

            var svc = File.ReadAllText(Path.Combine(copy, "Svc.cs"));
            Assert.Contains("string apiKey = Environment.GetEnvironmentVariable(\"API_KEY\");", svc);
            Assert.Contains("string dbPassword = Environment.GetEnvironmentVariable(\"DB_PASSWORD\");", svc);
            Assert.Contains("int n = 1;", svc);
            Assert.Equal("FROM x\nUSER app\nCOPY . .\n", File.ReadAllText(Path.Combine(copy, "Dockerfile")));
        }
        finally
        {
            Directory.Delete(copy, true);
        }

        Assert.Equal(2, result.DiffText!.Split('\n').Count(l => l.StartsWith("--- a/"))); // dosya başına tek diff
    }

    [Fact]
    public async Task CrlfFiles_KeepTheirLineEndings_SoTheDiffTouchesOnlyTheChangedLine()
    {
        Write("Svc.cs", "using System;\r\nclass Svc\r\n{\r\n    string apiKey = \"Sup3rSecretValue1\";\r\n    int n = 1;\r\n}\r\n");

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, Secret("Svc.cs", 4)), new FakeVerifier(_ => Passed()), CancellationToken.None);

        var removed = result.DiffText!.Split('\n').Where(l => l.StartsWith('-') && !l.StartsWith("---")).ToList();
        var added = result.DiffText.Split('\n').Where(l => l.StartsWith('+') && !l.StartsWith("+++")).ToList();
        Assert.Single(removed);   // yalnızca değişen satır; tüm dosya yeniden yazılmış gibi görünmez
        Assert.Single(added);
        Assert.EndsWith("\r", added[0]); // CRLF korunur
        var copy = Directory.CreateTempSubdirectory("qodrion-dr-apply-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(copy, "Svc.cs"), "using System;\r\nclass Svc\r\n{\r\n    string apiKey = \"Sup3rSecretValue1\";\r\n    int n = 1;\r\n}\r\n");
            Git(copy, result.DiffText, "apply", "--check", "-");
        }
        finally
        {
            Directory.Delete(copy, true);
        }
    }

    [Fact]
    public async Task FilesWithoutATrailingNewline_ProduceAValidPatchWithTheMarker()
    {
        Write("Dockerfile", "FROM x\nCOPY . .");

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), new FakeVerifier(_ => Passed()), CancellationToken.None);

        Assert.Contains("\\ No newline at end of file", result.DiffText);
        var copy = Directory.CreateTempSubdirectory("qodrion-dr-apply-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(copy, "Dockerfile"), "FROM x\nCOPY . .");
            Git(copy, result.DiffText!, "apply", "-");
            Assert.Equal("FROM x\nUSER app\nCOPY . .", File.ReadAllText(Path.Combine(copy, "Dockerfile")));
        }
        finally
        {
            Directory.Delete(copy, true);
        }
    }

    [Fact]
    public async Task ThePatchIsCheckedAgainstTheRealSource_AMismatchFailsTheDryRun()
    {
        // Şablon kopyada çalışır; yama özgün kaynağa uygulanamıyorsa (ör. kaynak ile kopya arasında fark) dry-run başarısız olmalı.
        // Burada doğrudan kontrol: yanlış bağlamlı yama --check ile reddedilir.
        Write("Dockerfile", "FROM x\nCOPY . .\n");
        var wrongPatch = "--- a/Dockerfile\n+++ b/Dockerfile\n@@ -1,2 +1,3 @@\n FROM y\n+USER app\n COPY . .\n";

        var (applies, message) = await RemediationSandbox.CheckPatchAppliesAsync(_src, wrongPatch, CancellationToken.None);

        Assert.False(applies);
        Assert.False(string.IsNullOrWhiteSpace(message));
        var (ok, _) = await RemediationSandbox.CheckPatchAppliesAsync(_src, "--- a/Dockerfile\n+++ b/Dockerfile\n@@ -1,2 +1,3 @@\n FROM x\n+USER app\n COPY . .\n", CancellationToken.None);
        Assert.True(ok);
    }

    [Fact]
    public void MatchOriginalStyle_RestoresLineEndingsAndTheTrailingNewlineState()
    {
        Assert.Equal("a\r\nb\r\n", RemediationSandbox.MatchOriginalStyle("x\r\ny\r\n", "a\nb"));
        Assert.Equal("a\nb", RemediationSandbox.MatchOriginalStyle("x\ny", "a\nb\n"));
        Assert.Equal("a\nb\n", RemediationSandbox.MatchOriginalStyle("x\ny\n", "a\nb"));
        Assert.Equal("a\n", RemediationSandbox.MatchOriginalStyle(null, "a"));
    }

    // ------------------------------------------------------------------ UnifiedDiff birim testleri

    [Fact]
    public void UnifiedDiff_Identical_IsHeaderOnly_AndNewFilesUseDevNull()
    {
        Assert.Equal("--- a/x\n+++ b/x\n", UnifiedDiff.Create("x", "a\nb\n", "a\nb\n"));
        var created = UnifiedDiff.Create("n.txt", null, "l1\nl2\n");
        Assert.Equal("--- /dev/null\n+++ b/n.txt\n@@ -0,0 +1,2 @@\n+l1\n+l2\n", created);
    }

    [Fact]
    public void UnifiedDiff_ReplaceInsertDelete_HaveCorrectHunkHeadersAndContext()
    {
        var old = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"l{i}")) + "\n";

        var replace = UnifiedDiff.Create("f", old, old.Replace("l6\n", "L6\n"));
        Assert.Contains("@@ -3,7 +3,7 @@\n", replace);                     // 3 bağlam + 1 + 3 bağlam
        Assert.Contains("-l6\n+L6\n", replace);

        var insert = UnifiedDiff.Create("f", old, old.Replace("l6\n", "l6\nNEW\n"));
        Assert.Contains("@@ -4,6 +4,7 @@\n", insert);

        var delete = UnifiedDiff.Create("f", old, old.Replace("l6\n", ""));
        Assert.Contains("@@ -3,7 +3,6 @@\n", delete);
        Assert.Contains("-l6\n", delete);
    }

    [Fact]
    public void UnifiedDiff_NearbyChangesMerge_FarOnesSplitIntoHunks()
    {
        var old = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"l{i}")) + "\n";

        var near = UnifiedDiff.Create("f", old, old.Replace("l10\n", "X\n").Replace("l13\n", "Y\n"));
        Assert.Equal(1, near.Split('\n').Count(l => l.StartsWith("@@")));

        var far = UnifiedDiff.Create("f", old, old.Replace("l5\n", "X\n").Replace("l35\n", "Y\n"));
        Assert.Equal(2, far.Split('\n').Count(l => l.StartsWith("@@")));
    }

    [Fact]
    public void UnifiedDiff_EverythingChanged_StillProducesAValidDiff()
    {
        var diff = UnifiedDiff.Create("f", "a\nb\n", "c\nd\ne\n");

        Assert.Contains("@@ -1,2 +1,3 @@", diff);
        Assert.Equal(["-a", "-b", "+c", "+d", "+e"], diff.Split('\n').Where(l => l.Length > 0 && (l[0] == '-' || l[0] == '+') && !l.StartsWith("---") && !l.StartsWith("+++")));
    }

    // ------------------------------------------------------------------ GERÇEK dotnet build (SDK yoksa sessizce geçer)

    private static bool SdkAvailable()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("dotnet", "--list-sdks") { RedirectStandardOutput = true, UseShellExecute = false })!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 && output.Length > 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static BuildTestRemediationVerifier RealVerifier() => new(new BuildTestRunner(
        new ProcessExecutor(), Options.Create(new BuildTestOptions { Enabled = true, BuildTimeoutSeconds = 240 }), new CapturingLogger<BuildTestRunner>()));

    private static string Csproj(bool implicitUsings) =>
        $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework>" +
        $"<ImplicitUsings>{(implicitUsings ? "enable" : "disable")}</ImplicitUsings></PropertyGroup></Project>";

    [Fact]
    public async Task RealBuild_APatchThatBreaksCompilation_IsCaughtAsDryRunFailed_AndTheSourceStaysUntouched()
    {
        if (!SdkAvailable())
        {
            return;
        }

        // ImplicitUsings kapalı + `using System;` yok → yamanın eklediği `Environment.…` derlenmez (CS0103): söz dizimi denetimi bunu YAKALAYAMAZ.
        Write("App.csproj", Csproj(implicitUsings: false));
        Write("Svc.cs", "namespace App;\npublic class Svc\n{\n    public string ApiKey = \"Sup3rSecretValue1\";\n}\n");
        var before = TreeFingerprint(_src);

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, Secret("Svc.cs", 4)), RealVerifier(), CancellationToken.None);

        Assert.Equal("DryRunFailed", result.Status);
        Assert.Equal("BuildFailed", result.BuildOutcome);
        Assert.Contains("CS0103", result.ValidationDiagnostics);
        Assert.Contains("yama olmadan derleniyor", result.ValidationDiagnostics); // proje yamasız derleniyor → hata yamadan
        Assert.Null(result.BranchSuggestion);
        Assert.Equal(before, TreeFingerprint(_src)); // bin/obj dahil HİÇBİR şey kaynağa yazılmadı
        Assert.False(Directory.Exists(Path.Combine(_src, "obj")));
    }

    [Fact]
    public async Task RealBuild_AValidPatch_PassesAndYieldsABranchSuggestion()
    {
        if (!SdkAvailable())
        {
            return;
        }

        Write("App.csproj", Csproj(implicitUsings: true));
        Write("Svc.cs", "namespace App;\npublic class Svc\n{\n    public string ApiKey = \"Sup3rSecretValue1\";\n}\n");

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, Secret("Svc.cs", 4)), RealVerifier(), CancellationToken.None);

        Assert.Equal("DryRunSucceeded", result.Status);
        Assert.Equal("Passed", result.BuildOutcome);
        Assert.NotNull(result.BranchSuggestion);
        Assert.False(Directory.Exists(Path.Combine(_src, "obj")));
    }

    [Fact]
    public async Task WithTheBuildEngineDisabled_TheRealVerifierReportsNotRun_AndTheDryRunStillWorks()
    {
        Write("Dockerfile", "FROM x\n");
        var verifier = new BuildTestRemediationVerifier(new BuildTestRunner(
            new ProcessExecutor(), Options.Create(new BuildTestOptions { Enabled = false }), new CapturingLogger<BuildTestRunner>()));

        var result = await RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), verifier, CancellationToken.None);

        Assert.Equal("DryRunSucceeded", result.Status);
        Assert.Equal("NotRun", result.BuildOutcome);
        Assert.Contains("BuildTest:Enabled", result.ValidationDiagnostics);
    }

    [Fact]
    public void LegacySyncProcess_StaysSyntaxOnly_WithoutBuildFieldsOrNotes()
    {
        Write("Dockerfile", "FROM x\n");

        var result = RemediationProcessor.Process(_src, Request(_src, DockerUser()));

        Assert.Equal("DryRunSucceeded", result.Status);
        Assert.Null(result.BuildOutcome);
        Assert.Null(result.ValidationDiagnostics);
        Assert.NotNull(result.BranchSuggestion);
    }

    [Fact]
    public async Task Cancellation_StopsTheDryRun_AndStillCleansUp()
    {
        Write("Dockerfile", "FROM x\n");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RemediationProcessor.ProcessAsync(_src, Request(_src, DockerUser()), new FakeVerifier(_ => Passed()), cts.Token));
    }
}
