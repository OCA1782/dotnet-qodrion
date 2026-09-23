using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class RoslynArchitectureAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, false, false, false, "dotnet-modern");

    [Fact]
    public async Task ControllerWithRepositoryField_ProducesArch002()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-arch-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderController.cs"), """
                namespace Sample.Api.Controllers;

                public class OrderController
                {
                    private readonly OrderRepository _orderRepository;

                    public OrderController(OrderRepository orderRepository)
                    {
                        _orderRepository = orderRepository;
                    }

                    public object Get(int id) => _orderRepository.FindById(id);
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ControllerWithComplexLogic_ProducesArch001()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-arch-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "PricingController.cs"), """
                namespace Sample.Api.Controllers;

                public class PricingController
                {
                    public decimal CalculatePrice(int quantity, string tier)
                    {
                        decimal price = 0;
                        if (tier == "gold") { price = quantity * 8; }
                        if (tier == "silver") { price = quantity * 9; }
                        if (tier == "bronze") { price = quantity * 10; }
                        for (int i = 0; i < quantity; i++) { price += 0.1m; }
                        return price;
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-001");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CleanController_DelegatingToService_ProducesNoArchFindings()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-arch-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "CustomerController.cs"), """
                namespace Sample.Api.Controllers;

                public class CustomerController
                {
                    private readonly ICustomerService _customerService;

                    public CustomerController(ICustomerService customerService)
                    {
                        _customerService = customerService;
                    }

                    public object Get(int id) => _customerService.GetById(id);
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Empty(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ApplicationLayer_InstantiatingConcreteRepository_ProducesArch003()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-arch-");
        try
        {
            var appDir = Directory.CreateDirectory(Path.Combine(dir.FullName, "Application"));
            await File.WriteAllTextAsync(Path.Combine(appDir.FullName, "OrderHandler.cs"), """
                namespace Sample.Application.Orders;

                public class OrderHandler
                {
                    public void Handle()
                    {
                        var repository = new SqlOrderRepository();
                        repository.Save(null);
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-003");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DomainLayer_WithEfCoreUsing_ProducesArch004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-arch-");
        try
        {
            var domainDir = Directory.CreateDirectory(Path.Combine(dir.FullName, "Domain"));
            await File.WriteAllTextAsync(Path.Combine(domainDir.FullName, "Order.cs"), """
                using Microsoft.EntityFrameworkCore;

                namespace Sample.Domain.Orders;

                public class Order
                {
                    public int Id { get; set; }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CircularProjectReference_ProducesArch005()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-arch-");
        try
        {
            var projectA = Directory.CreateDirectory(Path.Combine(dir.FullName, "A"));
            var projectB = Directory.CreateDirectory(Path.Combine(dir.FullName, "B"));

            await File.WriteAllTextAsync(Path.Combine(projectA.FullName, "A.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <ProjectReference Include="..\B\B.csproj" />
                  </ItemGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(projectB.FullName, "B.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <ProjectReference Include="..\A\A.csproj" />
                  </ItemGroup>
                </Project>
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-005");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ChangedFilesGiven_FileLocalFindingsAreFilteredButCircularCheckIsNot()
    {
        // QODR-0117 — ARCH-001..004 (file-local döngü) ChangedFiles'a göre
        // filtrelenir; ARCH-005 (DetectCircularProjectReferences) HER ZAMAN
        // tüm .csproj dosyalarını tarar — ChangedFiles'tan etkilenmemeli.
        var dir = Directory.CreateTempSubdirectory("qodrion-arch-");
        try
        {
            var projectA = Directory.CreateDirectory(Path.Combine(dir.FullName, "A"));
            var projectB = Directory.CreateDirectory(Path.Combine(dir.FullName, "B"));

            await File.WriteAllTextAsync(Path.Combine(projectA.FullName, "A.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <ProjectReference Include="..\B\B.csproj" />
                  </ItemGroup>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(projectB.FullName, "B.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <ProjectReference Include="..\A\A.csproj" />
                  </ItemGroup>
                </Project>
                """);

            var controllerPath = Path.Combine(projectA.FullName, "OrderController.cs");
            await File.WriteAllTextAsync(controllerPath, """
                namespace Sample.Api.Controllers;

                public class OrderController
                {
                    private readonly OrderRepository _orderRepository;

                    public OrderController(OrderRepository orderRepository)
                    {
                        _orderRepository = orderRepository;
                    }

                    public object Get(int id) => _orderRepository.FindById(id);
                }
                """);

            // ChangedFiles boş küme olarak verilir — hiçbir .cs dosyası "değişti" değil.
            var analyzer = new RoslynArchitectureAnalyzer();
            var context = new AnalyzerContext(dir.FullName, AnyTechStack, [], ChangedFiles: new HashSet<string>());
            var findings = await analyzer.AnalyzeAsync(context, CancellationToken.None);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-ARCH-002");
            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-ARCH-005");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var analyzer = new RoslynArchitectureAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
