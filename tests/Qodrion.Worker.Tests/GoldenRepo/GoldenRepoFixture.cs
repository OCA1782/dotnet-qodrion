namespace Qodrion.Worker.Tests.GoldenRepo;

/// <summary>
/// QODR-0054 — v6.1 bölüm 17 "Golden Risky Repo": 30 bilinçli ihlal, 6
/// aktif <c>BuiltInRuleCatalog</c> kategorisi x 5 (Architecture, Security,
/// ConfigDependency, Legacy, DockerCi, Test). Her dosya, ilgili
/// analyzer'ın kendi birim testlerinde zaten doğrulanmış tetikleyici
/// içerik desenini kullanır — böylece hangi `RuleId`'nin ateşleneceği
/// belirsiz değildir.
///
/// Not (kural sayısı gerçeği): `BuiltInRuleCatalog`'da tanımlı 5 Security
/// kuralından (`SEC-001..005`) yalnızca `QD-DOTNET-SEC-001`
/// (`GitleaksSecretScanner`) bir Worker analyzer'ı tarafından fiilen
/// üretiliyor; `SEC-002..005` katalogda var ama henüz hiçbir analyzer
/// tarafından üretilmiyor (bu fixture QODR-0054'te yazıldığı andaki
/// gerçeği yansıtıyor — `SEC-002..005` boşluğu daha sonra QODR-0085'te
/// `SecurityAnalyzer` ile kapatıldı, ama bu golden repo dosya yapısı o
/// tarihten sonra güncellenmedi). Bu yüzden Security kategorisindeki 5 ihlal, tek bir
/// kuralın (`SEC-001`) 5 ayrı örneği olarak kurgulanmıştır — 4'ü kendi
/// başına izole dosyalarda, 1'i ConfigDependency'nin `CONFIG-003`
/// (JSON `"ApiKey": "..."`) dosyasının doğal, kasıtlı olarak kabul
/// edilmiş yan etkisi olarak (aynı satırdaki tırnaklı değer hem
/// `ConfigSecurityAnalyzer` hem `GitleaksSecretScanner` tarafından
/// bağımsızca eşleşir). `CONFIG-001` (web.config connection-string
/// password) artık bu yan etkiyi üretmiyor — QODR-0055'te
/// `GenericSecretAssignmentPattern`'in tırnak zorunluluğu getirilmesiyle
/// (bkz. `GitleaksSecretScanner`), yalnızca gerçekten tırnaklı
/// (string-literal) değerler eşleşiyor; web.config'teki
/// "Password=RealSecret123!" değeri kendi başına tırnaksız olduğundan
/// artık eşleşmiyor.
///
/// Benzer şekilde DockerCi'de yalnızca 3 benzersiz `RuleId` (`DOCKER-SEC-
/// 001..003`) olduğundan, 5 ihlale ulaşmak için 3 ayrı Dockerfile
/// üzerinden kural tekrarı kullanılır (bkz. <see cref="ExpectedFindingCounts"/>).
/// </summary>
public static class GoldenRepoFixture
{
    /// <summary>
    /// Beklenen bulgu manifesti: her `RuleId` için kaç örnek üretilmesi
    /// gerektiği. Toplam = 30 (6 kategori x 5). Precision harness'i
    /// (<c>GoldenRepoPrecisionTests</c>) hem bu tam sayı eşleşmesini hem
    /// de Critical/High alt kümesindeki precision'ı doğrular.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> ExpectedFindingCounts = new Dictionary<string, int>
    {
        // Architecture (5) — RoslynArchitectureAnalyzer
        ["QD-DOTNET-ARCH-001"] = 1,
        ["QD-DOTNET-ARCH-002"] = 1,
        ["QD-DOTNET-ARCH-003"] = 1,
        ["QD-DOTNET-ARCH-004"] = 1,
        ["QD-DOTNET-ARCH-005"] = 1,

        // Security (5) — GitleaksSecretScanner (3 izole + 2 ConfigDependency yan etkisi)
        ["QD-DOTNET-SEC-001"] = 5,

        // ConfigDependency (5) — ConfigSecurityAnalyzer (3) + NuGetDependencyAnalyzer (2)
        ["QD-DOTNET-CONFIG-001"] = 1,
        ["QD-DOTNET-CONFIG-002"] = 1,
        ["QD-DOTNET-CONFIG-003"] = 1,
        ["QD-DOTNET-DEP-001"] = 1,
        ["QD-DOTNET-DEP-002"] = 1,

        // Legacy (5) — LegacyDotNetAnalyzer (4) + NuGetDependencyAnalyzer (1)
        ["QD-LEGACY-EOL-001"] = 1,
        ["QD-LEGACY-EOL-002"] = 1,
        ["QD-LEGACY-PATTERN-001"] = 1,
        ["QD-LEGACY-PATTERN-002"] = 1,
        ["QD-LEGACY-DEP-001"] = 1,

        // DockerCi (5) — DockerfileAnalyzer, 3 Dockerfile üzerinden kural tekrarı
        ["QD-DOCKER-SEC-001"] = 1,
        ["QD-DOCKER-SEC-002"] = 2,
        ["QD-DOCKER-SEC-003"] = 2,

        // Test (5) — TestDiscoveryAnalyzer (repo-wide TEST-001 + 4x TEST-002)
        ["QD-DOTNET-TEST-001"] = 1,
        ["QD-DOTNET-TEST-002"] = 4,
    };

    public const int TotalExpectedFindings = 30;

    /// <summary>Geçici bir dizinde golden repo fixture'ını oluşturur. Çağıran taraf dizini silmelidir.</summary>
    public static async Task<string> BuildAsync()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-golden-repo-").FullName;

        // --- Architecture (5) ---
        await WriteAsync(root, "OrderController.cs", """
            namespace GoldenRepo.Controllers;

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

        await WriteAsync(root, "PricingController.cs", """
            namespace GoldenRepo.Controllers;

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

        await WriteAsync(root, "Application/OrderHandler.cs", """
            namespace GoldenRepo.Application.Orders;

            public class OrderHandler
            {
                public void Handle()
                {
                    var repository = new SqlOrderRepository();
                    repository.Save(null);
                }
            }
            """);

        await WriteAsync(root, "Domain/Order.cs", """
            using Microsoft.EntityFrameworkCore;

            namespace GoldenRepo.Domain.Orders;

            public class Order
            {
                public int Id { get; set; }
            }
            """);

        await WriteAsync(root, "ProjA/A.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="..\ProjB\B.csproj" />
              </ItemGroup>
            </Project>
            """);
        await WriteAsync(root, "ProjB/B.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <ProjectReference Include="..\ProjA\A.csproj" />
              </ItemGroup>
            </Project>
            """);

        // --- Security (4 izole; 1'i ConfigDependency'nin CONFIG-003 dosyasından, aşağıda) ---
        await WriteAsync(root, "SecretAwsKey.cs", """var key = "AKIAABCDEFGHIJKLMNOP";""");
        await WriteAsync(root, "id_rsa.pem",
            "-----BEGIN RSA PRIVATE KEY-----\nMIIExampleKeyData\n-----END RSA PRIVATE KEY-----");
        await WriteAsync(root, "credentials.env", "password = \"S3cr3tRealPassw0rd1\"");
        await WriteAsync(root, "ApiToken.txt", "token = \"ghp_1234567890abcdefghijklmnop\"");

        // --- ConfigDependency (5) — yalnızca CONFIG-003 dosyası yan etki olarak SEC-001 üretir
        // (CONFIG-001'in web.config'teki "Password=RealSecret123!" değeri tırnaksız olduğundan,
        // QODR-0055 düzeltmesinden sonra Gitleaks generic pattern'iyle artık eşleşmiyor) ---
        await WriteAsync(root, "web.config", """
            <configuration>
              <connectionStrings>
                <add name="Default" connectionString="Server=.;Database=Db;User Id=sa;Password=RealSecret123!" />
              </connectionStrings>
            </configuration>
            """);
        await WriteAsync(root, "LegacySite/web.config", """
            <configuration>
              <system.web>
                <compilation debug="true" />
              </system.web>
            </configuration>
            """);
        await WriteAsync(root, "appsettings.secrets.json",
            """{ "ExternalApi": { "ApiKey": "sk-real-fedcba0987654321" } }""");
        await WriteAsync(root, "Old.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="9.0.1" />
              </ItemGroup>
            </Project>
            """);
        await WriteAsync(root, "Vulnerable.csproj", """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <PackageReference Include="Microsoft.OpenApi" Version="2.0.0" />
              </ItemGroup>
            </Project>
            """);

        // --- Legacy (5) ---
        await WriteAsync(root, "LegacyProj/Legacy.csproj", """
            <Project ToolsVersion="12.0">
              <PropertyGroup>
                <TargetFrameworkVersion>v4.0</TargetFrameworkVersion>
              </PropertyGroup>
            </Project>
            """);
        await WriteAsync(root, "Net8Proj/Net8.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        await WriteAsync(root, "LegacyWeb/MyService.svc", "<%@ ServiceHost %>");
        await WriteAsync(root, "LegacyWeb/Default.aspx", "<%@ Page %>");
        await WriteAsync(root, "packages.config", """
            <?xml version="1.0" encoding="utf-8"?>
            <packages>
              <package id="Newtonsoft.Json" version="13.0.3" targetFramework="net472" />
            </packages>
            """);

        // --- DockerCi (5) — 3 Dockerfile, kural tekrarıyla ---
        await WriteAsync(root, "docker/Dockerfile", "FROM mcr.microsoft.com/dotnet/aspnet:10.0\n");
        await WriteAsync(root, "worker/Dockerfile", "FROM python:latest\nUSER app\n");
        await WriteAsync(root, "agent/Dockerfile", "FROM alpine\nUSER app\nHEALTHCHECK CMD echo ok\n");

        // --- Test (5) — repo-wide TEST-001 (test projesi yok) + 4x TEST-002 ---
        await WriteAsync(root, "OrderService.cs", """
            namespace GoldenRepo.Services;

            public class OrderService
            {
                public void Place() { }
            }
            """);
        await WriteAsync(root, "PaymentService.cs", """
            namespace GoldenRepo.Services;

            public class PaymentService
            {
                public void Charge() { }
            }
            """);
        await WriteAsync(root, "InventoryService.cs", """
            namespace GoldenRepo.Services;

            public class InventoryService
            {
                public void Reserve() { }
            }
            """);
        await WriteAsync(root, "ShippingService.cs", """
            namespace GoldenRepo.Services;

            public class ShippingService
            {
                public void Dispatch() { }
            }
            """);

        return root;
    }

    private static async Task WriteAsync(string root, string relativePath, string content)
    {
        var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, content);
    }
}
