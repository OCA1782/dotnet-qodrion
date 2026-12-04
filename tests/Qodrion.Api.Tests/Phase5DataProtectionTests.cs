using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Qodrion.Api.Config;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0165 (Faz 5) — DataProtection anahtarları diskte ŞİFRELİ; sertifika rotasyonunda eski anahtarlar çözülür.</summary>
public class Phase5DataProtectionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "qodrion-dp-cert-" + Guid.NewGuid());

    public Phase5DataProtectionTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string NewCertificate(string name, string password = "pw")
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var path = Path.Combine(_root, name + ".pfx");
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, password));
        return path;
    }

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Host(string keysPath, string certPath, string? previous = null, string password = "pw")
    {
        var factory = new CustomWebApplicationFactory();
        return factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("DataProtection:KeysPath", keysPath);
            b.UseSetting("DataProtection:CertificatePath", certPath);
            b.UseSetting("DataProtection:CertificatePassword", password);
            if (previous is not null)
            {
                b.UseSetting("DataProtection:PreviousCertificatePaths:0", previous);
            }
        });
    }

    private static string Protect(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, string value) =>
        host.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Qodrion.Tests.Cert").Protect(value);

    private static string Unprotect(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, string payload) =>
        host.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Qodrion.Tests.Cert").Unprotect(payload);

    [Fact]
    public void Keys_AreEncryptedAtRest_AndStillRoundTrip()
    {
        var keys = Path.Combine(_root, "keys");
        var cert = NewCertificate("a");
        using var host = Host(keys, cert);

        var payload = Protect(host, "ghp_gizli-token");

        var keyFile = Assert.Single(Directory.GetFiles(keys, "key-*.xml"));
        var xml = File.ReadAllText(keyFile);
        Assert.Contains("EncryptedData", xml);          // X509 ile şifreli
        Assert.DoesNotContain("<masterKey", xml);        // düz metin master key YOK
        Assert.DoesNotContain("ghp_gizli-token", xml);
        Assert.Equal("ghp_gizli-token", Unprotect(host, payload));
    }

    [Fact]
    public void WithoutACertificate_KeysAreStoredWithoutCertificateEncryption_AsBefore()
    {
        var keys = Path.Combine(_root, "plain-keys");
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(b => b.UseSetting("DataProtection:KeysPath", keys));
        var provider = factory.Services.GetRequiredService<IDataProtectionProvider>();
        provider.CreateProtector("x").Protect("v");
        var xml = File.ReadAllText(Assert.Single(Directory.GetFiles(keys, "key-*.xml")));
        Assert.DoesNotContain("EncryptedData", xml);
    }

    [Fact]
    public void CertificateRotation_OldKeysRemainReadable_WhenThePreviousCertificateIsListed()
    {
        var keys = Path.Combine(_root, "rot-keys");
        var oldCert = NewCertificate("old");
        var newCert = NewCertificate("new");

        string payload;
        using (var before = Host(keys, oldCert))
        {
            payload = Protect(before, "uzun-omurlu-sir");
        }

        using (var after = Host(keys, newCert, previous: oldCert))
        {
            Assert.Equal("uzun-omurlu-sir", Unprotect(after, payload)); // eski sertifikayla şifreli anahtar hâlâ çözülür
        }
    }

    [Fact]
    public void CertificateRotation_WithoutThePreviousCertificate_CannotReadOldKeys()
    {
        var keys = Path.Combine(_root, "lost-keys");
        var oldCert = NewCertificate("old2");
        var newCert = NewCertificate("new2");
        string payload;
        using (var before = Host(keys, oldCert))
        {
            payload = Protect(before, "sir");
        }

        using var after = Host(keys, newCert); // eski sertifika verilmedi
        Assert.ThrowsAny<Exception>(() => Unprotect(after, payload));
    }

    [Fact]
    public void Validator_ReportsMissingCertificateFiles()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = "Host=x",
            ["Cors:AllowedOrigins:0"] = "http://localhost:3000",
            ["RabbitMq:Host"] = "r",
            ["DataProtection:KeysPath"] = "/k",
            ["DataProtection:CertificatePath"] = Path.Combine(_root, "yok.pfx"),
            ["DataProtection:PreviousCertificatePaths:0"] = Path.Combine(_root, "yok-eski.pfx"),
        }).Build();

        var errors = StartupConfigValidator.Validate(config, isDevelopment: false);

        Assert.Contains(errors, e => e.Contains("CertificatePath dosyası bulunamadı"));
        Assert.Contains(errors, e => e.Contains("PreviousCertificatePaths"));
    }
}
