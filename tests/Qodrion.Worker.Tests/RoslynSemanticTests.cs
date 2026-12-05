using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0169 — Roslyn semantic model: çözümlenmiş simgeye dayalı mimari kararlar (BCL tipi ≠ altyapı, kullanılmayan using ≠ ihlal, tam nitelikli başvuru yakalanır).</summary>
public class RoslynSemanticTests : IDisposable
{
    private static readonly ProjectTechStack Tech = new(false, true, false, false, false, "dotnet");
    private readonly string _root = Directory.CreateTempSubdirectory("qodrion-sem-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private async Task<IReadOnlyList<Finding>> RunAsync(IReadOnlySet<string>? changed = null)
    {
        Write("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
        return await new RoslynArchitectureAnalyzer().AnalyzeAsync(new AnalyzerContext(_root, Tech, [], changed), CancellationToken.None);
    }

    private static Finding Single(IEnumerable<Finding> findings, string rule) => Assert.Single(findings, f => f.RuleId == rule);

    // ------------------------------------------------------------------ ARCH-003: Application katmanı somut altyapı

    [Fact]
    public async Task Arch003_BclTypesEndingInContext_AreNotInfrastructure_ButHttpClientIs()
    {
        Write("Application/Validator.cs", """
            using System.ComponentModel.DataAnnotations;
            namespace Shop.Application;
            public class Validator { public void Run(object o) { var ctx = new ValidationContext(o); } }
            """);
        Write("Application/Fetcher.cs", """
            namespace Shop.Application;
            public class Fetcher { public void Run() { var c = new System.Net.Http.HttpClient(); } }
            """);

        var findings = await RunAsync();

        var hit = Single(findings, "QD-DOTNET-ARCH-003");
        Assert.EndsWith("Fetcher.cs", hit.FilePath);                    // HttpClient: altyapı
        Assert.DoesNotContain(findings, f => f.FilePath.EndsWith("Validator.cs")); // ValidationContext: BCL, FP elendi
        Assert.Equal("semantic", hit.EvidenceType);
        Assert.Equal(Confidence.High, hit.Confidence);
        Assert.Equal(2, hit.LineStart);
    }

    [Fact]
    public async Task Arch003_ProjectDefinedTypes_AreClassifiedByNameOrInheritanceChain()
    {
        Write("Application/Svc.cs", """
            namespace Shop.Application;
            public class Svc { public void Run() { var r = new OrderRepository(); } }
            public class OrderRepository { }
            """);
        Write("Application/Svc2.cs", """
            namespace Shop.Application;
            public class AppData : OrderRepository { }
            public class Svc2 { public void Run() { var d = new AppData(); } }
            """);
        Write("Application/Svc3.cs", """
            namespace Shop.Application;
            public class Plain { }
            public class Svc3 { public void Run() { var p = new Plain(); } }
            """);

        var findings = (await RunAsync()).Where(f => f.RuleId == "QD-DOTNET-ARCH-003").Select(f => Path.GetFileName(f.FilePath)).Order().ToList();

        Assert.Equal(["Svc.cs", "Svc2.cs"], findings);                  // Svc2: AppData : OrderRepository (miras zinciri); Svc3 temiz
    }

    [Fact]
    public async Task Arch003_UnresolvedTypes_FallBackToTheNameHeuristic_WithMediumConfidence()
    {
        Write("Application/Svc.cs", """
            namespace Shop.Application;
            public class Svc { public void Run() { var db = new AppDbContext(); } }   // EF Core başvurusu yok → çözümlenemez
            """);

        var hit = Single(await RunAsync(), "QD-DOTNET-ARCH-003");

        Assert.Equal("syntax", hit.EvidenceType);
        Assert.Equal(Confidence.Medium, hit.Confidence);
    }

    // ------------------------------------------------------------------ ARCH-004: Domain → Infrastructure

    [Fact]
    public async Task Arch004_AnUnusedInfrastructureUsing_IsNotAViolation_ButAUsedOneIs()
    {
        Write("Infrastructure/Db.cs", "namespace Shop.Infrastructure; public class Db { }");
        Write("Domain/Unused.cs", """
            using Shop.Infrastructure;
            namespace Shop.Domain;
            public class Unused { }
            """);
        Write("Domain/Used.cs", """
            using Shop.Infrastructure;
            namespace Shop.Domain;
            public class Used { public Db D = new Db(); }
            """);

        var findings = (await RunAsync()).Where(f => f.RuleId == "QD-DOTNET-ARCH-004").ToList();

        var hit = Assert.Single(findings);
        Assert.EndsWith("Used.cs", hit.FilePath);
        Assert.Equal("semantic", hit.EvidenceType);
        Assert.Equal(1, hit.LineStart);
    }

    [Fact]
    public async Task Arch004_FullyQualifiedReference_WithoutAUsing_IsCaught()
    {
        Write("Infrastructure/Db.cs", "namespace Shop.Infrastructure; public class Db { }");
        Write("Domain/Sneaky.cs", """
            namespace Shop.Domain;
            public class Sneaky { public Shop.Infrastructure.Db D = null!; }
            """);

        var hit = Single(await RunAsync(), "QD-DOTNET-ARCH-004");

        Assert.EndsWith("Sneaky.cs", hit.FilePath);
        Assert.Equal("semantic", hit.EvidenceType);
        Assert.Equal(2, hit.LineStart);
    }

    [Fact]
    public async Task Arch004_EfCoreUsing_IsStillCaughtByName_AsASyntaxFinding()
    {
        Write("Domain/Entity.cs", """
            using Microsoft.EntityFrameworkCore;
            namespace Shop.Domain;
            public class Entity { }
            """);

        var hit = Single(await RunAsync(), "QD-DOTNET-ARCH-004");

        Assert.Equal("syntax", hit.EvidenceType);
        Assert.Equal(Confidence.Medium, hit.Confidence);
        Assert.Equal(1, hit.LineStart);
    }

    [Fact]
    public async Task Arch004_TypesOutsideInfrastructure_AreNotFlagged()
    {
        Write("Domain/Order.cs", "namespace Shop.Domain; public class Order { public Money Total = new Money(); } public class Money { }");

        Assert.DoesNotContain(await RunAsync(), f => f.RuleId == "QD-DOTNET-ARCH-004");
    }

    // ------------------------------------------------------------------ ARCH-001/002: controller

    [Fact]
    public async Task Arch002_ConstructorInjectedRepository_IsCaught_ViaParameterTypes()
    {
        Write("Api/Orders.cs", """
            namespace Shop.Api;
            public interface IOrderRepository { }
            public class OrdersController { public OrdersController(IOrderRepository repo) { } }
            """);

        var hit = Single(await RunAsync(), "QD-DOTNET-ARCH-002");

        Assert.Equal("semantic", hit.EvidenceType);
        Assert.Equal(3, hit.LineStart);
    }

    [Fact]
    public async Task Arch002_BclTypeWithRepositoryLikeNameInAnotherNamespace_IsNotRepository_ButProjectInterfaceChainIs()
    {
        Write("Api/Items.cs", """
            namespace Shop.Api;
            public interface IReader { }
            public class ItemStore : IUserRepository { }
            public interface IUserRepository { }
            public class ItemsController { private readonly ItemStore _s = new ItemStore(); }
            """);
        Write("Api/Clean.cs", """
            namespace Shop.Api;
            public class CleanController { private readonly System.Collections.Generic.List<int> _l = new(); }
            """);

        var files = (await RunAsync()).Where(f => f.RuleId == "QD-DOTNET-ARCH-002").Select(f => Path.GetFileName(f.FilePath)).ToList();

        Assert.Equal(["Items.cs"], files);                              // ItemStore : IUserRepository → zincirle yakalanır
    }

    [Fact]
    public async Task Arch001_FatController_ReportsTheMethodLine()
    {
        Write("Api/Fat.cs", """
            namespace Shop.Api;
            public class FatController
            {
                public void Do(int x)
                {
                    if (x > 1) { } if (x > 2) { } if (x > 3) { }
                }
            }
            """);

        var hit = Single(await RunAsync(), "QD-DOTNET-ARCH-001");

        Assert.Equal(4, hit.LineStart);
        Assert.Equal("syntax", hit.EvidenceType);
    }

    // ------------------------------------------------------------------ yapı

    [Fact]
    public async Task Incremental_ReportsOnlyChangedFiles_ButStillResolvesTypesFromUnchangedOnes()
    {
        Write("Infrastructure/Db.cs", "namespace Shop.Infrastructure; public class Db { }");
        var changed = Write("Domain/Used.cs", """
            using Shop.Infrastructure;
            namespace Shop.Domain;
            public class Used { public Db D = new Db(); }
            """);
        Write("Domain/Other.cs", """
            using Shop.Infrastructure;
            namespace Shop.Domain;
            public class Other { public Db D = new Db(); }
            """);

        var findings = await RunAsync(new HashSet<string> { changed });

        var hit = Single(findings, "QD-DOTNET-ARCH-004");
        Assert.EndsWith("Used.cs", hit.FilePath);                       // yalnız değişen dosya raporlanır; Db tipi değişmeyen dosyadan çözüldü
        Assert.Equal("semantic", hit.EvidenceType);
    }

    [Fact]
    public async Task Arch005_CircularProjectReferences_StillDetected_WithoutALine()
    {
        Write("A/A.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"..\\B\\B.csproj\"/></ItemGroup></Project>");
        Write("B/B.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><ProjectReference Include=\"..\\A\\A.csproj\"/></ItemGroup></Project>");

        var hit = Single(await RunAsync(), "QD-DOTNET-ARCH-005");

        Assert.Null(hit.LineStart);
    }

    [Fact]
    public async Task VeryLargeRepositories_FallBackToSyntaxOnly_WithoutFailing()
    {
        Write("Application/Svc.cs", "namespace Shop.Application; public class Svc { public void Run() { var c = new System.Net.Http.HttpClient(); } }");
        for (var i = 0; i <= RoslynArchitectureAnalyzer.MaxSemanticFiles; i++)
        {
            Write($"Gen/G{i}.cs", $"namespace Gen; public class G{i} {{ }}");
        }

        var hit = Single(await RunAsync(), "QD-DOTNET-ARCH-003");

        Assert.Equal("syntax", hit.EvidenceType); // compilation kurulmadı → isim sezgisi ("HttpClient" soneki)
    }

    [Fact]
    public async Task BrokenSyntax_DoesNotThrow()
    {
        Write("Application/Broken.cs", "namespace X { class { public void ( }");

        var findings = await RunAsync();

        Assert.NotNull(findings);
    }
}
