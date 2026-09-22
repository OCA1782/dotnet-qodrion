using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0109 — `EphemeralDataProtectionProvider`, ASP.NET Core'un test
/// amaçlı, host'suz kullanılabilen `IDataProtectionProvider`
/// implementasyonu (gerçek uygulamada `AddDataProtection()`'ın kaydettiği
/// kalıcı sağlayıcının yerini alır — burada anahtar kalıcılığı önemli
/// değil, tek bir test çalışması içinde şifrele/çöz simetrisi yeterli).
/// </summary>
public class AiProviderResolverTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    [Fact]
    public async Task ResolveAsync_TenantWithNoConfig_ReturnsDefaultProvider()
    {
        await using var db = CreateContext();
        var defaultProvider = new StubAiProvider();
        var resolver = new AiProviderResolver(db, defaultProvider, new EphemeralDataProtectionProvider());

        var resolved = await resolver.ResolveAsync(Guid.NewGuid());

        Assert.Same(defaultProvider, resolved);
    }

    [Fact]
    public async Task ResolveAsync_TenantWithAnthropicConfig_ReturnsAnthropicProvider()
    {
        await using var db = CreateContext();
        var dataProtectionProvider = new EphemeralDataProtectionProvider();
        var protector = dataProtectionProvider.CreateProtector(AiProviderResolver.DataProtectionPurpose);

        var tenantId = Guid.NewGuid();
        db.TenantAiConfigs.Add(new TenantAiConfig
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Provider = AiOptions.AnthropicProvider,
            EncryptedApiKey = protector.Protect("tenant-anthropic-key"),
            Model = "claude-tenant-model",
        });
        await db.SaveChangesAsync();

        var resolver = new AiProviderResolver(db, new StubAiProvider(), dataProtectionProvider);
        var resolved = await resolver.ResolveAsync(tenantId);

        Assert.IsType<AnthropicAiProvider>(resolved);
    }

    [Fact]
    public async Task ResolveAsync_TenantWithOpenAiConfig_ReturnsOpenAiProvider()
    {
        await using var db = CreateContext();
        var dataProtectionProvider = new EphemeralDataProtectionProvider();
        var protector = dataProtectionProvider.CreateProtector(AiProviderResolver.DataProtectionPurpose);

        var tenantId = Guid.NewGuid();
        db.TenantAiConfigs.Add(new TenantAiConfig
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Provider = AiOptions.OpenAiProvider,
            EncryptedApiKey = protector.Protect("tenant-openai-key"),
            Model = "gpt-tenant-model",
        });
        await db.SaveChangesAsync();

        var resolver = new AiProviderResolver(db, new StubAiProvider(), dataProtectionProvider);
        var resolved = await resolver.ResolveAsync(tenantId);

        Assert.IsType<OpenAiAiProvider>(resolved);
    }

    [Fact]
    public async Task ResolveAsync_DifferentTenantsGetDifferentProviders()
    {
        await using var db = CreateContext();
        var dataProtectionProvider = new EphemeralDataProtectionProvider();
        var protector = dataProtectionProvider.CreateProtector(AiProviderResolver.DataProtectionPurpose);

        var anthropicTenantId = Guid.NewGuid();
        var unconfiguredTenantId = Guid.NewGuid();
        db.TenantAiConfigs.Add(new TenantAiConfig
        {
            Id = Guid.NewGuid(),
            TenantId = anthropicTenantId,
            Provider = AiOptions.AnthropicProvider,
            EncryptedApiKey = protector.Protect("tenant-key"),
            Model = "claude-tenant-model",
        });
        await db.SaveChangesAsync();

        var defaultProvider = new StubAiProvider();
        var resolver = new AiProviderResolver(db, defaultProvider, dataProtectionProvider);

        Assert.IsType<AnthropicAiProvider>(await resolver.ResolveAsync(anthropicTenantId));
        Assert.Same(defaultProvider, await resolver.ResolveAsync(unconfiguredTenantId));
    }
}
