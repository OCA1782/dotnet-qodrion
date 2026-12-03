using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0158 — `DataProtection:KeysPath` verildiğinde anahtarlar diskte
/// saklanmalı; böylece host/konteyner yeniden başlasa bile DB'deki şifreli
/// Git PAT'leri ve AI API anahtarları çözülebilir kalır.
/// </summary>
public class DataProtectionPersistenceTests
{
    private static WebApplicationFactoryHandle CreateHost(string keysPath) =>
        new(new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?> { ["DataProtection:KeysPath"] = keysPath }))));

    [Fact]
    public void ProtectedPayload_SurvivesHostRestart_WhenKeysPathIsConfigured()
    {
        var keysPath = Path.Combine(Path.GetTempPath(), "qodrion-tests-dpkeys-" + Guid.NewGuid());
        try
        {
            string protectedValue;
            using (var first = CreateHost(keysPath))
            {
                protectedValue = first.Protector().Protect("ghp_secret-token");
            }

            Assert.NotEmpty(Directory.GetFiles(keysPath, "key-*.xml"));

            using var second = CreateHost(keysPath);
            Assert.Equal("ghp_secret-token", second.Protector().Unprotect(protectedValue));
        }
        finally
        {
            if (Directory.Exists(keysPath))
            {
                Directory.Delete(keysPath, recursive: true);
            }
        }
    }

    private sealed class WebApplicationFactoryHandle(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory) : IDisposable
    {
        public IDataProtector Protector() =>
            factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Qodrion.Tests.DataProtectionPersistence");

        public void Dispose() => factory.Dispose();
    }
}
