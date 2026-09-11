using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

public class GitleaksSecretScannerTests
{
    private static readonly ProjectTechStack AnyTechStack = new(true, true, false, false, false, "dotnet-modern");

    [Fact]
    public void CanAnalyze_AlwaysTrue()
    {
        var scanner = new GitleaksSecretScanner();
        Assert.True(scanner.CanAnalyze(AnyTechStack));
    }

    [Fact]
    public async Task DetectsAwsAccessKey()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-secret-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "Settings.cs"),
                "var key = \"AKIAABCDEFGHIJKLMNOP\";");

            var findings = await RunScanAsync(dir.FullName);

            var finding = Assert.Single(findings);
            Assert.Equal("QD-DOTNET-SEC-001", finding.RuleId);
            Assert.Equal(Severity.Critical, finding.Severity);
            Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", finding.Title);
            Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", finding.RemediationHint ?? "");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DetectsPrivateKeyHeader()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-secret-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "id_rsa.pem"),
                "-----BEGIN RSA PRIVATE KEY-----\nMIIExampleKeyData\n-----END RSA PRIVATE KEY-----");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Contains(findings, f => f.Title.Contains("Private Key"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DetectsGenericHardcodedPassword()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-secret-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "appsettings.json"),
                "{ \"AdminPassword\": \"S3cr3tRealPassw0rd!\" }");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Single(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PlaceholderValues_DoNotProduceFalsePositives()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-secret-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "appsettings.json"),
                "{ \"Jwt\": { \"Secret\": \"REPLACE_WITH_A_STRONG_SECRET\" }, \"Db\": { \"Password\": \"changeme\" } }");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Empty(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task IgnoredDirectories_AreNotScanned()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-secret-");
        try
        {
            var binDir = Directory.CreateDirectory(Path.Combine(dir.FullName, "bin"));
            await File.WriteAllTextAsync(Path.Combine(binDir.FullName, "Leaked.cs"),
                "var key = \"AKIAABCDEFGHIJKLMNOP\";");

            var findings = await RunScanAsync(dir.FullName);

            Assert.Empty(findings);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static async Task<IReadOnlyList<Finding>> RunScanAsync(string rootPath)
    {
        var scanner = new GitleaksSecretScanner();
        var context = new AnalyzerContext(rootPath, AnyTechStack, []);
        return await scanner.AnalyzeAsync(context, CancellationToken.None);
    }
}
