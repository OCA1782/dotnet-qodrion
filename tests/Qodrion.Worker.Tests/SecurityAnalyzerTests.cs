using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class SecurityAnalyzerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, false, false, false, "dotnet-modern");

    [Fact]
    public async Task ControllerActionWithoutAuthorizeOrAllowAnonymous_ProducesSec002()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderController.cs"), """
                namespace Sample.Api.Controllers;

                public class OrderController : ControllerBase
                {
                    [HttpGet]
                    public object Get(int id) => null;
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-SEC-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ControllerActionWithAuthorize_DoesNotProduceSec002()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderController.cs"), """
                namespace Sample.Api.Controllers;

                [Authorize]
                public class OrderController : ControllerBase
                {
                    [HttpGet]
                    public object Get(int id) => null;
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-002");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AllowAnyOriginWithAllowCredentials_ProducesSec003()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Program.cs"), """
                var builder = WebApplication.CreateBuilder(args);
                builder.Services.AddCors(options =>
                {
                    options.AddPolicy("Dangerous", policy =>
                    {
                        policy.AllowAnyOrigin().AllowCredentials();
                    });
                });
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-SEC-003");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AllowAnyOriginWithoutCredentials_DoesNotProduceSec003()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Program.cs"), """
                var builder = WebApplication.CreateBuilder(args);
                builder.Services.AddCors(options =>
                {
                    options.AddPolicy("Open", policy =>
                    {
                        policy.AllowAnyOrigin();
                    });
                });
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-003");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Md5Create_ProducesSec004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Hasher.cs"), """
                namespace Sample;

                public class Hasher
                {
                    public byte[] Hash(byte[] input)
                    {
                        using var md5 = MD5.Create();
                        return md5.ComputeHash(input);
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-SEC-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Sha256Create_DoesNotProduceSec004()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Hasher.cs"), """
                namespace Sample;

                public class Hasher
                {
                    public byte[] Hash(byte[] input)
                    {
                        using var sha256 = SHA256.Create();
                        return sha256.ComputeHash(input);
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-004");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SqlCommandWithStringConcatenation_ProducesSec005()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderRepository.cs"), """
                namespace Sample;

                public class OrderRepository
                {
                    public void Find(string id)
                    {
                        var command = new SqlCommand("SELECT * FROM Orders WHERE Id = " + id);
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.RuleId == "QD-DOTNET-SEC-005");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SqlCommandWithParameterizedQuery_DoesNotProduceSec005()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-sec-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "OrderRepository.cs"), """
                namespace Sample;

                public class OrderRepository
                {
                    public void Find(string id)
                    {
                        var command = new SqlCommand("SELECT * FROM Orders WHERE Id = @id");
                        command.Parameters.AddWithValue("@id", id);
                    }
                }
                """);

            var findings = await RunScanAsync(dir.FullName);

            Assert.DoesNotContain(findings, f => f.RuleId == "QD-DOTNET-SEC-005");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var analyzer = new SecurityAnalyzer();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await analyzer.AnalyzeAsync(context, CancellationToken.None);
    }
}
