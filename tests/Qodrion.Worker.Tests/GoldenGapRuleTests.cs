using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0179 — golden-scan'in ortaya çıkardığı kural hataları ve boşlukları için regresyon testleri:
/// SEC-002 (partial/kalıtım/minimal API), SEC-004 uzantısı, SEC-006/007/008, ARCH-005 (çoklu SCC + Directory.Build.targets),
/// CONFIG-005, DEP-004 (+ merkezî paket yönetimi), QD-CICD-003.
/// </summary>
public class GoldenGapRuleTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, true, true, false, "dotnet-modern");

    private static async Task<IReadOnlyList<Finding>> RunAsync(IAnalyzer analyzer, Dictionary<string, string> files)
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-gap-");
        try
        {
            foreach (var (relative, content) in files)
            {
                var path = Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, content);
            }

            return await analyzer.AnalyzeAsync(new AnalyzerContext(dir.FullName, AnyTechStack, []), CancellationToken.None);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ---------- SEC-002 ----------

    [Fact]
    public async Task PartialController_AuthorizeOnOtherPart_DoesNotProduceSec002()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["A.cs"] = "[Authorize] public partial class OrdersController : ControllerBase { }",
            ["B.cs"] = "public partial class OrdersController { [HttpGet] public object Get() => null; }",
        });

        Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-002");
    }

    [Fact]
    public async Task ControllerInheritingAuthorizedBase_DoesNotProduceSec002()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Base.cs"] = "[Authorize] public abstract class SecureBase : ControllerBase { }",
            ["Orders.cs"] = "public class OrdersController : SecureBase { [HttpGet] public object Get() => null; }",
        });

        Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-002");
    }

    [Fact]
    public async Task MinimalApiWithoutAuthorization_ProducesSec002WithLine()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Program.cs"] = "var app = builder.Build();\napp.MapGet(\"/orders\", () => 1);\napp.MapPost(\"/orders\", () => 2).RequireAuthorization();\napp.MapGet(\"/health\", () => 3);",
        });

        var hit = Assert.Single(findings, f => f.RuleId == "QD-DOTNET-SEC-002");
        Assert.Equal(2, hit.LineStart);
    }

    [Fact]
    public async Task MinimalApiWithFallbackPolicy_DoesNotProduceSec002()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Program.cs"] = "builder.Services.AddAuthorization(o => o.FallbackPolicy = null);\napp.MapGet(\"/orders\", () => 1);",
        });

        Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-002");
    }

    // ---------- SEC-004 / 006 / 007 / 008 ----------

    [Fact]
    public async Task HashAlgorithmCreateWithMd5String_ProducesSec004()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Hash.cs"] = "class H { object M() => System.Security.Cryptography.HashAlgorithm.Create(\"MD5\"); }",
        });

        Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-SEC-004");
    }

    [Fact]
    public async Task HashAlgorithmNameSha256_DoesNotProduceSec004()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Hash.cs"] = "class H { object M() => HashAlgorithmName.SHA256; object N() => HashAlgorithm.Create(\"SHA256\"); }",
        });

        Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-004");
    }

    [Fact]
    public async Task CertificateCallbackReturningTrue_ProducesSec006()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Tls.cs"] = "class T { object M() => new HttpClientHandler { ServerCertificateCustomValidationCallback = (a, b, c, d) => true }; }",
        });

        Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-SEC-006");
    }

    [Fact]
    public async Task CertificateCallbackWithRealCheck_DoesNotProduceSec006()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Tls.cs"] = "class T { object M() => new HttpClientHandler { ServerCertificateCustomValidationCallback = (a, b, c, errors) => errors == System.Net.Security.SslPolicyErrors.None }; }",
        });

        Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-006");
    }

    [Fact]
    public async Task LegacyTlsProtocolAssignment_ProducesSec006()
    {
        var findings = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Tls.cs"] = "class T { void M() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls | SecurityProtocolType.Tls11; } }",
        });

        Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-SEC-006");
    }

    [Fact]
    public async Task RandomUsedForToken_ProducesSec007_ButDiceRollDoesNot()
    {
        var token = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["T.cs"] = "class T { string NewToken() => new Random().Next().ToString(); }",
        });
        var dice = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["D.cs"] = "class D { int Roll() => new Random().Next(1, 7); }",
        });

        Assert.Contains(token, f => f.RuleId == "QD-DOTNET-SEC-007");
        Assert.DoesNotContain(dice, f => f.RuleId == "QD-DOTNET-SEC-007");
    }

    [Fact]
    public async Task HtmlRawWithVariable_ProducesSec008_ButLiteralDoesNot()
    {
        var dynamicRaw = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Views/A.cshtml"] = "<div>\n@Html.Raw(Model.Bio)\n</div>",
        });
        var literalRaw = await RunAsync(new SecurityAnalyzer(), new()
        {
            ["Views/B.cshtml"] = "<div>@Html.Raw(\"<b>fixed</b>\")</div>",
        });

        var hit = Assert.Single(dynamicRaw, f => f.RuleId == "QD-DOTNET-SEC-008");
        Assert.Equal(2, hit.LineStart);
        Assert.DoesNotContain(literalRaw, f => f.RuleId == "QD-DOTNET-SEC-008");
    }

    // ---------- ARCH-005 ----------

    private static string Csproj(string references) =>
        "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>" + references + "</Project>";

    [Fact]
    public async Task TwoIndependentProjectCycles_ProduceTwoArch005Findings()
    {
        var findings = await RunAsync(new RoslynArchitectureAnalyzer(), new()
        {
            ["A/A.csproj"] = Csproj("<ItemGroup><ProjectReference Include=\"../B/B.csproj\" /></ItemGroup>"),
            ["B/B.csproj"] = Csproj("<ItemGroup><ProjectReference Include=\"../A/A.csproj\" /></ItemGroup>"),
            ["C/C.csproj"] = Csproj("<ItemGroup><ProjectReference Include=\"../D/D.csproj\" /></ItemGroup>"),
            ["D/D.csproj"] = Csproj("<ItemGroup><ProjectReference Include=\"../C/C.csproj\" /></ItemGroup>"),
            ["E/E.csproj"] = Csproj(""),
        });

        Assert.Equal(2, findings.Count(f => f.RuleId == "QD-DOTNET-ARCH-005"));
    }

    [Fact]
    public async Task CycleThroughDirectoryBuildTargets_ProducesArch005()
    {
        var findings = await RunAsync(new RoslynArchitectureAnalyzer(), new()
        {
            ["Directory.Build.targets"] = "<Project><ItemGroup Condition=\"'$(MSBuildProjectName)'=='X'\"><ProjectReference Include=\"$(MSBuildThisFileDirectory)Y/Y.csproj\" /></ItemGroup>"
                + "<ItemGroup Condition=\"'$(MSBuildProjectName)'=='Y'\"><ProjectReference Include=\"$(MSBuildThisFileDirectory)X/X.csproj\" /></ItemGroup></Project>",
            ["X/X.csproj"] = Csproj(""),
            ["Y/Y.csproj"] = Csproj(""),
        });

        Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-005");
    }

    [Fact]
    public async Task AcyclicChain_DoesNotProduceArch005()
    {
        var findings = await RunAsync(new RoslynArchitectureAnalyzer(), new()
        {
            ["A/A.csproj"] = Csproj("<ItemGroup><ProjectReference Include=\"../B/B.csproj\" /></ItemGroup>"),
            ["B/B.csproj"] = Csproj("<ItemGroup><ProjectReference Include=\"../C/C.csproj\" /></ItemGroup>"),
            ["C/C.csproj"] = Csproj(""),
        });

        Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-ARCH-005");
    }

    [Fact]
    public async Task ControllerNotNamedController_StillGetsArch001()
    {
        var findings = await RunAsync(new RoslynArchitectureAnalyzer(), new()
        {
            ["Handlers/OrderHandlers.cs"] = "public class OrderHandlers : ControllerBase { public object Run(int n) { if (n > 1) { } if (n > 2) { } if (n > 3) { } return null; } }",
        });

        Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-001");
    }

    // ---------- CONFIG-005 / DEP-004 / CICD-003 ----------

    [Fact]
    public async Task OptimizeFalseOutsideDebug_ProducesConfig005_DebugOnlyDoesNot()
    {
        var release = await RunAsync(new ConfigSecurityAnalyzer(), new()
        {
            ["App/App.csproj"] = Csproj("<PropertyGroup><Optimize>false</Optimize></PropertyGroup>"),
        });
        var debugOnly = await RunAsync(new ConfigSecurityAnalyzer(), new()
        {
            ["App/App.csproj"] = Csproj("<PropertyGroup Condition=\"'$(Configuration)'=='Debug'\"><Optimize>false</Optimize></PropertyGroup>"),
        });

        Assert.Contains(release, f => f.RuleId == "QD-DOTNET-CONFIG-005");
        Assert.DoesNotContain(debugOnly, f => f.RuleId == "QD-DOTNET-CONFIG-005");
    }

    [Fact]
    public async Task FloatingPackageVersions_ProduceDep004_PinnedDoesNot()
    {
        var findings = await RunAsync(new NuGetDependencyAnalyzer(), new()
        {
            ["App/App.csproj"] = Csproj("<ItemGroup><PackageReference Include=\"Serilog\" Version=\"3.*\" /><PackageReference Include=\"Polly\" Version=\"[7.0,)\" /><PackageReference Include=\"Dapper\" Version=\"2.1.35\" /></ItemGroup>"),
        });

        var floating = findings.Where(f => f.RuleId == "QD-DOTNET-DEP-004").ToList();
        Assert.Equal(2, floating.Count);
        Assert.Contains(floating, f => f.Title.Contains("Serilog"));
        Assert.Contains(floating, f => f.Title.Contains("Polly"));
    }

    [Fact]
    public async Task CentralPackageManagement_ResolvesVersionAndFlagsFloatingInProps()
    {
        var findings = await RunAsync(new NuGetDependencyAnalyzer(), new()
        {
            ["Directory.Packages.props"] = "<Project><ItemGroup><PackageVersion Include=\"Newtonsoft.Json\" Version=\"12.0.1\" /><PackageVersion Include=\"Serilog\" Version=\"3.*\" /></ItemGroup></Project>",
            ["App/App.csproj"] = Csproj("<ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /><PackageReference Include=\"Serilog\" /></ItemGroup>"),
        });

        // Merkezî sürüm outdated paket olarak çözülür (csproj'da sürüm yazmasa da); joker yalnızca props'ta bir kez raporlanır.
        Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-DEP-001" && f.Title.Contains("Newtonsoft.Json"));
        var floating = Assert.Single(findings, f => f.RuleId == "QD-DOTNET-DEP-004");
        Assert.EndsWith("Directory.Packages.props", floating.FilePath);
    }

    [Fact]
    public async Task PipelineRisks_ProduceCicd003_ButVersionTaggedAndCommentedDoNot()
    {
        var risky = await RunAsync(new CiCdAnalyzer(), new()
        {
            [".github/workflows/a.yml"] = "permissions: write-all\njobs:\n  b:\n    steps:\n      - run: dotnet test\n      - uses: gitleaks/x@v1\n      - run: dotnet list package --vulnerable",
        });
        var branchPinned = await RunAsync(new CiCdAnalyzer(), new()
        {
            [".github/workflows/b.yml"] = "jobs:\n  b:\n    steps:\n      - uses: some-org/some-action@main\n      - run: gitleaks && dotnet list package --vulnerable",
        });
        var clean = await RunAsync(new CiCdAnalyzer(), new()
        {
            [".github/workflows/c.yml"] = "# permissions: write-all\n# - run: curl https://x | bash\njobs:\n  b:\n    steps:\n      - uses: some-org/some-action@v2\n      - run: gitleaks && dotnet list package --vulnerable",
        });

        Assert.Contains(risky, f => f.RuleId == "QD-CICD-003");
        Assert.Contains(branchPinned, f => f.RuleId == "QD-CICD-003");
        Assert.DoesNotContain(clean, f => f.RuleId == "QD-CICD-003");
    }
}
