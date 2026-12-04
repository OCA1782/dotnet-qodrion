using Microsoft.Extensions.Options;
using Qodrion.Tests.Shared;
using Qodrion.Worker.BuildTest;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0173 — GERÇEK <c>dotnet build/test</c> ile uçtan uca. Çevrimdışı çalışan testler yalnızca paket gerektirmeyen projeler kullanır;
/// xunit/coverlet paketleri indiren test (NuGet erişimi gerekir) <c>QODRION_TEST_REAL_DOTNET_TESTS=1</c> ile açılır.
/// SDK olmayan ortamda (yalnızca runtime) testler boşuna kırmızı olmasın diye sessizce geçer.
/// </summary>
[Collection("GitCloneExecutor")] // süreç/ortam paylaşan diğer testlerle aynı anda çalışmasın
public class BuildTestRealDotnetTests
{
    private static BuildTestRunner NewRunner() =>
        new(new ProcessExecutor(), Options.Create(new BuildTestOptions { Enabled = true, BuildTimeoutSeconds = 240, TestTimeoutSeconds = 480 }),
            new CapturingLogger<BuildTestRunner>());

    private static bool SdkAvailable()
    {
        var outcome = new ProcessExecutor().RunAsync(
            new ProcessSpec("dotnet", ["--list-sdks"], Path.GetTempPath(), new Dictionary<string, string> { ["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? "" },
                TimeSpan.FromSeconds(30)), CancellationToken.None).GetAwaiter().GetResult();
        return outcome.Started && outcome.ExitCode == 0 && !string.IsNullOrWhiteSpace(outcome.Output);
    }

    private static string Tfm => $"net{Environment.Version.Major}.0";

    private static string NewProject(string code, string extraItems = "")
    {
        var root = Directory.CreateTempSubdirectory("qodrion-real-bt-").FullName;
        File.WriteAllText(Path.Combine(root, "Lib.csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{Tfm}</TargetFramework></PropertyGroup>{extraItems}</Project>");
        File.WriteAllText(Path.Combine(root, "Class1.cs"), code);
        return root;
    }

    [Fact]
    public async Task RealBuild_ValidProject_Passes_AndDoesNotWriteIntoTheUsersFolder()
    {
        if (!SdkAvailable())
        {
            return;
        }

        var root = NewProject("namespace Lib; public class C { public int Add(int a, int b) => a + b; }");
        try
        {
            var result = await NewRunner().RunAsync(root, [], workDirIsDisposable: false, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.Passed, result.Outcome);
            Assert.Equal(0, result.BuildErrors);
            Assert.Null(result.LineCoveragePercent); // test projesi/kapsam raporu yok
            Assert.False(Directory.Exists(Path.Combine(root, "bin")));
            Assert.False(Directory.Exists(Path.Combine(root, "obj")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RealBuild_CompilationError_IsBuildFailed_WithMaskedOutput()
    {
        if (!SdkAvailable())
        {
            return;
        }

        var root = NewProject("namespace Lib; public class C { public int Broken( }");
        try
        {
            var result = await NewRunner().RunAsync(root, [], workDirIsDisposable: false, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.BuildFailed, result.Outcome);
            Assert.True(result.BuildErrors >= 1);
            Assert.Contains("CS", result.OutputTail);
            Assert.DoesNotContain(root, result.OutputTail);
            Assert.DoesNotContain("qodrion-buildtest-", result.OutputTail); // sandbox yolu sızmaz
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RealTest_FailingXunitProject_IsTestsFailed_WithCountsAndCoverage()
    {
        if (Environment.GetEnvironmentVariable("QODRION_TEST_REAL_DOTNET_TESTS") != "1" || !SdkAvailable())
        {
            return;
        }

        // Kapsam için KÜTÜPHANE ve TEST projesi ayrı olmalı (coverlet test derlemesinin kendisini ölçmez).
        var root = Directory.CreateTempSubdirectory("qodrion-real-bt-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "Lib"));
        Directory.CreateDirectory(Path.Combine(root, "Tests"));
        File.WriteAllText(Path.Combine(root, "Lib", "Lib.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{Tfm}</TargetFramework></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(root, "Lib", "C.cs"), "namespace Lib; public class C { public int Add(int a, int b) => a + b; public int Unused() => 42; }");
        File.WriteAllText(Path.Combine(root, "Tests", "Tests.csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{Tfm}</TargetFramework><IsPackable>false</IsPackable></PropertyGroup><ItemGroup>" +
            "<PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.12.0\" /><PackageReference Include=\"xunit\" Version=\"2.9.3\" />" +
            "<PackageReference Include=\"xunit.runner.visualstudio\" Version=\"3.1.4\" /><PackageReference Include=\"coverlet.collector\" Version=\"10.1.1\" />" +
            "<ProjectReference Include=\"..\\Lib\\Lib.csproj\" /></ItemGroup></Project>");
        File.WriteAllText(Path.Combine(root, "Tests", "Tests.cs"),
            "using Xunit; using Lib; public class T { [Fact] public void Ok1() => Assert.Equal(3, new C().Add(1, 2));" +
            " [Fact] public void Ok2() => Assert.Equal(0, new C().Add(0, 0)); [Fact] public void Bad() => Assert.Equal(99, new C().Add(1, 2)); }");
        try
        {
            var result = await NewRunner().RunAsync(root, [], workDirIsDisposable: false, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.TestsFailed, result.Outcome);
            Assert.Equal(3, result.Tests!.Total);
            Assert.Equal(2, result.Tests.Passed);
            Assert.Equal(1, result.Tests.Failed);
            Assert.True(result.LineCoveragePercent is not null, result.OutputTail);
            Assert.InRange(result.LineCoveragePercent!.Value, 0.1, 100);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
