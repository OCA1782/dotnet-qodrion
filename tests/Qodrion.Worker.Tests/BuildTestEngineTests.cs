using System.Diagnostics;
using Microsoft.Extensions.Options;
using Qodrion.Tests.Shared;
using Qodrion.Worker.BuildTest;
using Qodrion.Worker.Messaging;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0173 — build/test motoru: ayrıştırıcılar, bağımlılık grafı, runner (sahte yürütücüyle) ve gerçek süreç yürütücü.</summary>
[Collection("BuildTestEngine")] // süreç-genel ortam değişkeni değiştirir → seri koleksiyon (bkz. TestHygieneTests)
public class BuildTestEngineTests
{
    // ------------------------------------------------------------------ Ayrıştırıcılar

    [Fact]
    public void ParseBuildSummary_ReadsTheLastErrorAndWarningCounts()
    {
        const string output = "Build FAILED.\n    2 Warning(s)\n    3 Error(s)\n\nTime Elapsed 00:00:01";

        Assert.Equal((3, 2), BuildTestParsers.ParseBuildSummary(output));
        Assert.Equal((0, 0), BuildTestParsers.ParseBuildSummary("nothing here"));
    }

    [Fact]
    public void ParseTrx_SumsFailuresAndDerivesSkipped()
    {
        const string trx = """
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <ResultSummary outcome="Failed"><Counters total="10" executed="8" passed="6" failed="2" error="0" timeout="0" aborted="0" notExecuted="2"/></ResultSummary>
            </TestRun>
            """;

        var summary = BuildTestParsers.ParseTrx(trx)!;

        Assert.Equal(new TestRunSummary(10, 6, 2, 2), summary);
        Assert.Null(BuildTestParsers.ParseTrx("<not-trx/>"));
        Assert.Null(BuildTestParsers.ParseTrx("<<broken"));
    }

    [Fact]
    public void Sum_AddsUpSeveralTestProjects()
    {
        var total = BuildTestParsers.Sum([new TestRunSummary(3, 3, 0, 0), new TestRunSummary(5, 3, 1, 1)]);

        Assert.Equal(new TestRunSummary(8, 6, 1, 1), total);
        Assert.Equal(new TestRunSummary(0, 0, 0, 0), BuildTestParsers.Sum([]));
    }

    [Fact]
    public void Cobertura_CombinesLineCoverageAcrossReports_ByLineCountsNotByAveragingRates()
    {
        var a = BuildTestParsers.ParseCobertura("""<coverage line-rate="0.5" lines-covered="50" lines-valid="100"/>""")!.Value;
        var b = BuildTestParsers.ParseCobertura("""<coverage line-rate="1" lines-covered="10" lines-valid="10"/>""")!.Value;

        Assert.Equal((50L, 100L), a);
        Assert.Equal(54.5, BuildTestParsers.CombineCoverage([a, b])); // 60/110, oranların ortalaması (%75) DEĞİL
        Assert.Null(BuildTestParsers.CombineCoverage([]));
        Assert.Null(BuildTestParsers.CombineCoverage([(0L, 0L)]));
        Assert.Null(BuildTestParsers.ParseCobertura("""<coverage line-rate="0.5"/>"""));
        Assert.Null(BuildTestParsers.ParseCobertura("<<broken"));
    }

    [Fact]
    public void Cobertura_WithTheDoctypeCoverletEmits_IsParsed_AndTheDtdIsNotResolved()
    {
        const string real = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE coverage SYSTEM "http://cobertura.sourceforge.net/xml/coverage-04.dtd">
            <coverage line-rate="0.5" branch-rate="1" version="1.9" timestamp="1" lines-covered="1" lines-valid="2" branches-covered="0" branches-valid="0"><packages/></coverage>
            """;
        Assert.Equal((1L, 2L), BuildTestParsers.ParseCobertura(real)!.Value);

        // XXE: dış varlık çözümlenmez (içerik okunmaz), ayrıştırma çökmez.
        const string xxe = "<?xml version=\"1.0\"?><!DOCTYPE c [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><coverage lines-covered=\"1\" lines-valid=\"1\">&x;</coverage>";
        BuildTestParsers.ParseCobertura(xxe); // atmamalı
    }

    [Fact]
    public void Tail_KeepsTheEnd_AndMasksWorkingDirectories()
    {
        var output = "error in /tmp/qodrion-buildtest-xyz/src/A.cs line 1\n" + new string('x', 100) + "END";

        var masked = BuildTestParsers.Tail(output, 4000, "/tmp/qodrion-buildtest-xyz");
        Assert.Contains("<workdir>/src/A.cs", masked);
        Assert.DoesNotContain("qodrion-buildtest-xyz", masked);

        var cut = BuildTestParsers.Tail(output, 10);
        Assert.Equal(11, cut.Length);
        Assert.StartsWith("…", cut);
        Assert.EndsWith("END", cut);
    }

    // ------------------------------------------------------------------ Bağımlılık grafı (Blast Radius)

    private static string Proj(string root, string relative, string xml)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, xml);
        return path;
    }

    private static string RefXml(params string[] refs) =>
        "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>" +
        string.Concat(refs.Select(r => $"<ProjectReference Include=\"{r}\" />")) + "</ItemGroup></Project>";

    [Fact]
    public void DependencyGraph_CountsTransitiveDependents_AndIgnoresTestProjects()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-graph-").FullName;
        try
        {
            // Core ← Domain ← Api ; Core ← Worker ; Tests (test projesi) hepsini kullanır
            Proj(root, "Core/Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
            Proj(root, "Domain/Domain.csproj", RefXml(@"..\Core\Core.csproj"));
            Proj(root, "Api/Api.csproj", RefXml(@"..\Domain\Domain.csproj"));
            Proj(root, "Worker/Worker.csproj", RefXml(@"..\Core\Core.csproj"));
            Proj(root, "Tests/Tests.csproj",
                "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"xunit\" Version=\"2\"/>" +
                "<ProjectReference Include=\"..\\Core\\Core.csproj\"/></ItemGroup></Project>");

            var graph = ProjectDependencyGraph.Build(root, null).ToDictionary(i => i.ProjectName);

            Assert.Equal(4, graph.Count); // test projesi düğüm değil
            Assert.Equal(3, graph["Core"].Dependents); // Domain, Api (dolaylı), Worker — Tests sayılmaz
            Assert.Equal(1, graph["Domain"].Dependents);
            Assert.Equal(0, graph["Api"].Dependents);
            Assert.Equal(0, graph["Worker"].Dependents);
            Assert.All(graph.Values, i => Assert.Equal(4, i.TotalProjects));
            Assert.Equal(Path.Combine(root, "Core"), graph["Core"].ProjectDir);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DependencyGraph_SurvivesCyclesBrokenProjectsAndMissingReferences()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-graph-").FullName;
        try
        {
            Proj(root, "A/A.csproj", RefXml(@"..\B\B.csproj", @"..\Missing\Missing.csproj"));
            Proj(root, "B/B.csproj", RefXml(@"..\A\A.csproj")); // döngü
            Proj(root, "Broken/Broken.csproj", "<Project><oops");
            Proj(root, "TestFlag/TestFlag.csproj", "<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>");

            var graph = ProjectDependencyGraph.Build(root, null).ToDictionary(i => i.ProjectName);

            Assert.Equal(["A", "B"], graph.Keys.Order());
            Assert.Equal(1, graph["A"].Dependents);
            Assert.Equal(1, graph["B"].Dependents);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DependencyGraph_EmptyWhenThereAreNoProjects()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-graph-").FullName;
        try
        {
            Assert.Empty(ProjectDependencyGraph.Build(root, null));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ------------------------------------------------------------------ Runner (sahte süreç yürütücüyle)

    private sealed class FakeExecutor(Func<ProcessSpec, ProcessOutcome> handler) : IProcessExecutor
    {
        public List<ProcessSpec> Calls { get; } = [];

        public Task<ProcessOutcome> RunAsync(ProcessSpec spec, CancellationToken cancellationToken)
        {
            Calls.Add(spec);
            return Task.FromResult(handler(spec));
        }
    }

    private static BuildTestRunner Runner(IProcessExecutor executor, bool enabled = true, int maxProjects = 20) =>
        new(executor, Options.Create(new BuildTestOptions { Enabled = enabled, MaxProjects = maxProjects, MaxOutputChars = 500 }),
            new CapturingLogger<BuildTestRunner>());

    private static string SourceWithSolution()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-bt-src-").FullName;
        File.WriteAllText(Path.Combine(root, "App.sln"), "");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        File.WriteAllText(Path.Combine(root, "src", "A.csproj"), "<Project/>");
        Directory.CreateDirectory(Path.Combine(root, "bin"));
        File.WriteAllText(Path.Combine(root, "bin", "junk.dll"), "x");
        return root;
    }

    private static ProcessOutcome Ok(string output = "") => new(0, output, TimedOut: false, Started: true);

    private static string ResultsDirOf(ProcessSpec spec) => spec.Arguments[spec.Arguments.ToList().IndexOf("--results-directory") + 1];

    [Fact]
    public async Task Runner_Disabled_DoesNotStartAnyProcess()
    {
        var exec = new FakeExecutor(_ => Ok());

        var result = await Runner(exec, enabled: false).RunAsync("/x", [], workDirIsDisposable: true, CancellationToken.None);

        Assert.Equal(BuildTestOutcomes.NotRun, result.Outcome);
        Assert.Contains("BuildTest:Enabled", result.Reason);
        Assert.Empty(exec.Calls);
    }

    [Theory]
    [InlineData(false, 0, "")]
    [InlineData(false, 1, "")]
    [InlineData(true, 0, "   ")] // çalışma zamanı imajı: `dotnet --list-sdks` boş
    public async Task Runner_WithoutAnSdk_ReportsNotRun(bool started, int exitCode, string output)
    {
        var exec = new FakeExecutor(_ => new ProcessOutcome(exitCode, output, false, started));
        var src = SourceWithSolution();
        try
        {
            var result = await Runner(exec).RunAsync(src, [], true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.NotRun, result.Outcome);
            Assert.Contains("SDK", result.Reason);
            Assert.Single(exec.Calls); // yalnızca SDK yoklaması
        }
        finally
        {
            Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_NoSolutionOrProject_ReportsNotRun()
    {
        var exec = new FakeExecutor(_ => Ok("9.0.0 [/sdk]"));
        var empty = Directory.CreateTempSubdirectory("qodrion-bt-empty-").FullName;
        try
        {
            var result = await Runner(exec).RunAsync(empty, [], true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.NotRun, result.Outcome);
            Assert.Contains("bulunamadı", result.Reason);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_Passed_AggregatesTestsAndCoverage_AndUsesTheSolutionAsTheOnlyTarget()
    {
        var exec = new FakeExecutor(spec =>
        {
            if (spec.Arguments[0] == "test")
            {
                var results = ResultsDirOf(spec);
                var guidDir = Path.Combine(results, "8f0c1a52-6a52-4a5b-9f43-2b1d3c4e5f60");
                Directory.CreateDirectory(guidDir);
                Directory.CreateDirectory(Path.Combine(results, "_host_2026", "In", "host"));
                // coverlet raporu TRX'in In/ klasörüne de kopyalar: sayılmamalı (yoksa 75/200 olurdu)
                File.WriteAllText(Path.Combine(results, "_host_2026", "In", "host", "coverage.cobertura.xml"), """<coverage lines-covered="0" lines-valid="100"/>""");
                File.WriteAllText(Path.Combine(results, "r1.trx"), """<TestRun><ResultSummary><Counters total="4" passed="4" failed="0"/></ResultSummary></TestRun>""");
                File.WriteAllText(Path.Combine(guidDir, "coverage.cobertura.xml"), """<coverage lines-covered="75" lines-valid="100"/>""");
                return Ok("Passed!");
            }

            return spec.Arguments[0] == "build" ? Ok("    1 Warning(s)\n    0 Error(s)") : Ok("9.0.0 [/sdk]");
        });
        var src = SourceWithSolution();
        try
        {
            var result = await Runner(exec).RunAsync(src, [], workDirIsDisposable: true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.Passed, result.Outcome);
            Assert.Equal(new TestRunSummary(4, 4, 0, 0), result.Tests);
            Assert.Equal(75.0, result.LineCoveragePercent);
            Assert.Equal(1, result.BuildWarnings);
            var buildCalls = exec.Calls.Where(c => c.Arguments[0] == "build").ToList();
            Assert.Single(buildCalls);
            Assert.EndsWith("App.sln", buildCalls[0].Arguments[1]);
            Assert.Equal(src, buildCalls[0].WorkingDirectory); // tek kullanımlık klasör: yerinde build
            Assert.Contains("--no-build", exec.Calls.Single(c => c.Arguments[0] == "test").Arguments);
        }
        finally
        {
            Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_BuildFailure_ReportsErrorsAndAMaskedBoundedTail_AndSkipsTests()
    {
        var src = SourceWithSolution();
        var exec = new FakeExecutor(spec => spec.Arguments[0] == "build"
            ? new ProcessOutcome(1, $"{src}/src/A.cs(1,1): error CS1002\n" + new string('y', 2000) + "\n    4 Error(s)", false, true)
            : Ok("9.0.0 [/sdk]"));
        try
        {
            var result = await Runner(exec).RunAsync(src, [], true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.BuildFailed, result.Outcome);
            Assert.Equal(4, result.BuildErrors);
            Assert.True(result.OutputTail!.Length <= 501);
            Assert.DoesNotContain(src, result.OutputTail);
            Assert.DoesNotContain(exec.Calls, c => c.Arguments[0] == "test");
        }
        finally
        {
            Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_FailedTests_AreReportedWithCounts()
    {
        var exec = new FakeExecutor(spec =>
        {
            if (spec.Arguments[0] == "test")
            {
                File.WriteAllText(Path.Combine(ResultsDirOf(spec), "r.trx"), """<TestRun><ResultSummary><Counters total="5" passed="3" failed="2"/></ResultSummary></TestRun>""");
                return new ProcessOutcome(1, "Failed!", false, true);
            }

            return Ok("9.0.0 [/sdk]");
        });
        var src = SourceWithSolution();
        try
        {
            var result = await Runner(exec).RunAsync(src, [], true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.TestsFailed, result.Outcome);
            Assert.Equal(new TestRunSummary(5, 3, 2, 0), result.Tests);
            Assert.Equal("2 test başarısız.", result.Reason);
        }
        finally
        {
            Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_TestRunnerCrashWithoutTrx_IsStillAFailure()
    {
        var exec = new FakeExecutor(spec => spec.Arguments[0] == "test" ? new ProcessOutcome(1, "crash", false, true) : Ok("9.0.0 [/sdk]"));
        var src = SourceWithSolution();
        try
        {
            var result = await Runner(exec).RunAsync(src, [], true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.TestsFailed, result.Outcome);
            Assert.Equal("dotnet test başarısız oldu.", result.Reason);
        }
        finally
        {
            Directory.Delete(src, recursive: true);
        }
    }

    [Theory]
    [InlineData("build")]
    [InlineData("test")]
    public async Task Runner_Timeout_IsReportedDistinctly(string timedOutStep)
    {
        var exec = new FakeExecutor(spec => spec.Arguments[0] == timedOutStep ? new ProcessOutcome(-1, "partial", TimedOut: true, Started: true) : Ok("9.0.0 [/sdk]"));
        var src = SourceWithSolution();
        try
        {
            var result = await Runner(exec).RunAsync(src, [], true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.TimedOut, result.Outcome);
            Assert.Contains("saniyede tamamlanmadı", result.Reason);
        }
        finally
        {
            Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_UserFolder_IsCopiedToASandbox_SoNoBuildOutputIsWrittenToTheOriginal()
    {
        string? buildDir = null;
        var exec = new FakeExecutor(spec =>
        {
            if (spec.Arguments[0] == "build")
            {
                buildDir = spec.WorkingDirectory;
                Assert.True(File.Exists(Path.Combine(spec.WorkingDirectory, "App.sln"))); // kopya var
                Assert.False(File.Exists(Path.Combine(spec.WorkingDirectory, "bin", "junk.dll"))); // bin/obj kopyalanmaz
            }

            return Ok("9.0.0 [/sdk]");
        });
        var src = SourceWithSolution();
        try
        {
            await Runner(exec).RunAsync(src, [], workDirIsDisposable: false, CancellationToken.None);

            Assert.NotNull(buildDir);
            Assert.NotEqual(src, buildDir);
            Assert.False(Directory.Exists(buildDir)); // sandbox temizlenir
            Assert.True(File.Exists(Path.Combine(src, "App.sln"))); // orijinal dokunulmadı
        }
        finally
        {
            Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_ChildEnvironment_ContainsNoWorkerSecrets_AndIsRedirectedToTheSandbox()
    {
        Environment.SetEnvironmentVariable("RabbitMq__Password", "super-secret");
        Environment.SetEnvironmentVariable("QODRION_SECRET_PROBE", "super-secret");
        var exec = new FakeExecutor(_ => Ok("9.0.0 [/sdk]"));
        var src = SourceWithSolution();
        try
        {
            await Runner(exec).RunAsync(src, [], true, CancellationToken.None);

            Assert.All(exec.Calls, call =>
            {
                Assert.DoesNotContain("super-secret", call.Environment.Values);
                Assert.DoesNotContain(call.Environment.Keys, k => k.StartsWith("RabbitMq", StringComparison.OrdinalIgnoreCase));
                Assert.Equal("1", call.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]);
                Assert.Equal(call.Environment["HOME"], call.Environment["DOTNET_CLI_HOME"]);
                Assert.StartsWith(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), call.Environment["NUGET_PACKAGES"]);
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("RabbitMq__Password", null);
            Environment.SetEnvironmentVariable("QODRION_SECRET_PROBE", null);
            Directory.Delete(src, recursive: true);
        }
    }

    [Fact]
    public async Task Runner_WithoutASolution_BuildsEachProject_UpToTheLimit()
    {
        var exec = new FakeExecutor(_ => Ok("9.0.0 [/sdk]"));
        var root = Directory.CreateTempSubdirectory("qodrion-bt-multi-").FullName;
        try
        {
            foreach (var name in new[] { "C", "A", "B" })
            {
                Proj(root, $"{name}/{name}.csproj", "<Project/>");
            }

            await Runner(exec, maxProjects: 2).RunAsync(root, [], true, CancellationToken.None);

            var targets = exec.Calls.Where(c => c.Arguments[0] == "build").Select(c => Path.GetFileName(c.Arguments[1])).ToList();
            Assert.Equal(["A.csproj", "B.csproj"], targets); // sıralı, sınırlı
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ------------------------------------------------------------------ Gerçek süreç yürütücü

    [Fact]
    public async Task ProcessExecutor_CapturesOutput_ExitCode_AndRunsWithACleanEnvironment()
    {
        Environment.SetEnvironmentVariable("QODRION_LEAK_PROBE", "leaked");
        try
        {
            var spec = EnvPrintSpec(TimeSpan.FromSeconds(30));
            var outcome = await new ProcessExecutor().RunAsync(spec, CancellationToken.None);

            Assert.True(outcome.Started);
            Assert.Equal(0, outcome.ExitCode);
            Assert.Contains("marker=ok", outcome.Output);
            Assert.DoesNotContain("leaked", outcome.Output);
        }
        finally
        {
            Environment.SetEnvironmentVariable("QODRION_LEAK_PROBE", null);
        }
    }

    [Fact]
    public async Task ProcessExecutor_KillsTheProcessTreeOnTimeout()
    {
        var spec = SleepSpec(TimeSpan.FromMilliseconds(500));
        var sw = Stopwatch.StartNew();

        var outcome = await new ProcessExecutor().RunAsync(spec, CancellationToken.None);

        Assert.True(outcome.TimedOut);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task ProcessExecutor_MissingExecutable_ReportsNotStarted()
    {
        var spec = new ProcessSpec("qodrion-no-such-binary-xyz", [], Path.GetTempPath(), new Dictionary<string, string>(), TimeSpan.FromSeconds(5));

        var outcome = await new ProcessExecutor().RunAsync(spec, CancellationToken.None);

        Assert.False(outcome.Started);
    }

    [Fact]
    public async Task ProcessExecutor_HostCancellationPropagates()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ProcessExecutor().RunAsync(SleepSpec(TimeSpan.FromSeconds(60)), cts.Token));
    }

    private static Dictionary<string, string> MinimalEnv()
    {
        var env = new Dictionary<string, string> { ["marker"] = "ok" };
        foreach (var name in new[] { "PATH", "SystemRoot" })
        {
            if (Environment.GetEnvironmentVariable(name) is { } v)
            {
                env[name] = v;
            }
        }

        return env;
    }

    private static ProcessSpec EnvPrintSpec(TimeSpan timeout) => OperatingSystem.IsWindows()
        ? new ProcessSpec("cmd.exe", ["/c", "set"], Path.GetTempPath(), MinimalEnv(), timeout)
        : new ProcessSpec("/bin/sh", ["-c", "env"], Path.GetTempPath(), MinimalEnv(), timeout);

    private static ProcessSpec SleepSpec(TimeSpan timeout) => OperatingSystem.IsWindows()
        ? new ProcessSpec("powershell.exe", ["-NoProfile", "-Command", "Start-Sleep 60"], Path.GetTempPath(), MinimalEnv(), timeout)
        : new ProcessSpec("/bin/sh", ["-c", "sleep 60"], Path.GetTempPath(), MinimalEnv(), timeout);

    // ------------------------------------------------------------------ ScanWorker sinyalleri

    [Fact]
    public async Task ScanWorker_ComputeSignals_AlwaysBuildsTheGraph_AndRunsBuildTestOnlyWhenRequested()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-sig-").FullName;
        try
        {
            Proj(root, "Core/Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
            Proj(root, "App/App.csproj", RefXml(@"..\Core\Core.csproj"));
            var runner = new RecordingRunner();
            var worker = NewWorker(runner);

            var without = await worker.ComputeSignalsAsync(
                new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), root, []), workDirIsDisposable: true, CancellationToken.None);
            var with = await worker.ComputeSignalsAsync(
                new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), root, [], BuildTestEnabled: true), workDirIsDisposable: false, CancellationToken.None);

            Assert.Equal(1, without.ProjectImpacts!.Single(i => i.ProjectName == "Core").Dependents);
            Assert.Null(without.BuildTest);
            Assert.Equal(1, runner.Calls); // yalnızca istenen taramada çalıştı
            Assert.Equal("Passed", with.BuildTest!.Outcome);
            Assert.Equal(88.5, with.BuildTest.LineCoveragePercent);
            Assert.Equal(7, with.BuildTest.TestsPassed);
            Assert.False(runner.LastWorkDirIsDisposable); // yerel yol → kopya gerekir
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanWorker_ComputeSignals_RunnerCrashBecomesNotRun_NeverFailsTheScan()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-sig-").FullName;
        try
        {
            var worker = NewWorker(new ThrowingRunner());

            var signals = await worker.ComputeSignalsAsync(
                new ScanRequested(Guid.NewGuid(), Guid.NewGuid(), root, [], BuildTestEnabled: true), true, CancellationToken.None);

            Assert.Equal(BuildTestOutcomes.NotRun, signals.BuildTest!.Outcome);
            Assert.Empty(signals.ProjectImpacts!);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class RecordingRunner : IBuildTestRunner
    {
        public int Calls { get; private set; }
        public bool LastWorkDirIsDisposable { get; private set; }

        public Task<BuildTestResult> RunAsync(string rootPath, IReadOnlyList<string> ignoreRules, bool workDirIsDisposable, CancellationToken cancellationToken)
        {
            Calls++;
            LastWorkDirIsDisposable = workDirIsDisposable;
            return Task.FromResult(new BuildTestResult(BuildTestOutcomes.Passed, 0, 2, new TestRunSummary(7, 7, 0, 0), 88.5));
        }
    }

    private sealed class ThrowingRunner : IBuildTestRunner
    {
        public Task<BuildTestResult> RunAsync(string rootPath, IReadOnlyList<string> ignoreRules, bool workDirIsDisposable, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

    private static ScanWorker NewWorker(IBuildTestRunner runner) =>
        new(Options.Create(new RabbitMqOptions()), Options.Create(new Qodrion.Worker.Analyzers.CveLookupOptions()), null!, null!, null!, runner,
            new Qodrion.Worker.Isolation.InProcessAnalyzerExecutor(), new CapturingLogger<ScanWorker>());
}

[CollectionDefinition("BuildTestEngine", DisableParallelization = true)]
public class BuildTestEngineCollection;
