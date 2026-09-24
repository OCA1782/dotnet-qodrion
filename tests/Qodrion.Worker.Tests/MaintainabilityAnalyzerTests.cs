using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class MaintainabilityAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, false, false, false, "dotnet-modern");

    [Fact]
    public async Task HighComplexityMethod_ProducesQual001()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            var conditions = string.Join('\n', Enumerable.Range(0, 12).Select(i => $"        if (x == {i}) {{ y += {i}; }}"));
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Complex.cs"), $$"""
                namespace Sample;

                public class Complex
                {
                    public int Compute(int x)
                    {
                        int y = 0;
                {{conditions}}
                        return y;
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-QUAL-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SimpleMethod_DoesNotProduceQual001()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Simple.cs"), """
                namespace Sample;

                public class Simple
                {
                    public int Add(int a, int b) => a + b;
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-QUAL-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LongMethod_ProducesQual002()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            var lines = string.Join('\n', Enumerable.Range(0, 80).Select(i => $"        var v{i} = {i};"));
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Long.cs"), $$"""
                namespace Sample;

                public class Long
                {
                    public void DoWork()
                    {
                {{lines}}
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-QUAL-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task EmptyCatchBlock_ProducesQual003()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Swallow.cs"), """
                namespace Sample;

                public class Swallow
                {
                    public void Run()
                    {
                        try
                        {
                            DoSomething();
                        }
                        catch (Exception)
                        {
                        }
                    }

                    private void DoSomething() { }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-QUAL-003");
            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-QUAL-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CatchBlockWithoutLoggingOrRethrow_ProducesQual004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Silent.cs"), """
                namespace Sample;

                public class Silent
                {
                    private bool _failed;

                    public void Run()
                    {
                        try
                        {
                            DoSomething();
                        }
                        catch (Exception)
                        {
                            _failed = true;
                        }
                    }

                    private void DoSomething() { }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-QUAL-004");
            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-QUAL-003");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CatchBlockWithLogging_DoesNotProduceQual004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Logged.cs"), """
                namespace Sample;

                public class Logged
                {
                    private readonly ILogger _logger;

                    public void Run()
                    {
                        try
                        {
                            DoSomething();
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "failed");
                        }
                    }

                    private void DoSomething() { }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-QUAL-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task BlockingResultAccess_ProducesQual005()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Blocking.cs"), """
                namespace Sample;

                public class Blocking
                {
                    public int Run()
                    {
                        var task = ComputeAsync();
                        return task.Result;
                    }

                    private System.Threading.Tasks.Task<int> ComputeAsync() => System.Threading.Tasks.Task.FromResult(1);
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-QUAL-005");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ChangedFilesGiven_OnlyAnalyzesThoseFiles()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-qual-");
        try
        {
            var unchangedFile = Path.Combine(dir.FullName, "Swallow.cs");
            await File.WriteAllTextAsync(unchangedFile, """
                namespace Sample;

                public class Swallow
                {
                    public void Run()
                    {
                        try { DoSomething(); }
                        catch (Exception) { }
                    }

                    private void DoSomething() { }
                }
                """);

            var analyzer = new MaintainabilityAnalyzer();
            var context = new AnalyzerContext(dir.FullName, AnyTechStack, [], ChangedFiles: new HashSet<string>());
            var findings = await analyzer.AnalyzeAsync(context, CancellationToken.None);

            Assert.Empty(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var analyzer = new MaintainabilityAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
