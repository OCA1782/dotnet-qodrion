using Microsoft.Extensions.Time.Testing;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0166 — .NET yaşam döngüsü TARİHE göre hesaplanır. Önceki hata: .NET 8/9 desteği 10 Kasım 2026'da bittiği
/// halde analyzer "12 ay içinde bitecek" (Medium) demeye devam ediyordu.
/// </summary>
public class DotNetLifecycleRegistryTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Theory]
    [InlineData(8, 2025, 11, 9, LifecycleState.Supported)]          // bitişe 12 aydan fazla (12 ay + 1 gün)
    [InlineData(8, 2025, 11, 10, LifecycleState.NearEndOfSupport)]  // pencerenin ilk günü
    [InlineData(8, 2026, 11, 9, LifecycleState.NearEndOfSupport)]   // bitişten önceki son gün
    [InlineData(8, 2026, 11, 10, LifecycleState.EndOfSupport)]      // bitiş günü
    [InlineData(9, 2026, 12, 4, LifecycleState.EndOfSupport)]       // BUGÜN: .NET 9 artık destek dışı
    [InlineData(10, 2026, 12, 4, LifecycleState.Supported)]
    [InlineData(10, 2027, 11, 14, LifecycleState.NearEndOfSupport)]
    [InlineData(10, 2028, 11, 14, LifecycleState.EndOfSupport)]
    [InlineData(6, 2024, 11, 12, LifecycleState.EndOfSupport)]
    [InlineData(5, 2030, 1, 1, LifecycleState.EndOfSupport)]
    [InlineData(2, 2021, 8, 21, LifecycleState.EndOfSupport)]
    [InlineData(3, 2022, 12, 12, LifecycleState.NearEndOfSupport)]
    [InlineData(99, 2026, 12, 4, LifecycleState.Supported)]         // bilinmeyen/yeni sürüm: sahte alarm yok
    public void Classify_UsesTheEndOfSupportDate(int major, int y, int m, int d, LifecycleState expected) =>
        Assert.Equal(expected, DotNetLifecycleRegistry.Classify(major, D(y, m, d)));

    [Fact]
    public void Registry_Net8And9ShareTheDocumentedEndDate_AndEveryMajorHasADate()
    {
        Assert.Equal(D(2026, 11, 10), DotNetLifecycleRegistry.EndOfSupportDates[8]);
        Assert.Equal(D(2026, 11, 10), DotNetLifecycleRegistry.EndOfSupportDates[9]);
        Assert.Equal(D(2028, 11, 14), DotNetLifecycleRegistry.EndOfSupportDates[10]);
        foreach (var major in new[] { 2, 3, 5, 6, 7, 8, 9, 10 })
        {
            Assert.True(DotNetLifecycleRegistry.EndOfSupportDates.ContainsKey(major), $".NET {major} için tarih yok");
        }
    }

    private static async Task<IReadOnlyList<Finding>> ScanAsync(string target, DateTimeOffset now)
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-lifecycle-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "App.csproj"),
                $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{target}</TargetFramework></PropertyGroup></Project>");
            var analyzer = new LegacyDotNetAnalyzer(new FakeTimeProvider(now));
            return await analyzer.AnalyzeAsync(
                new AnalyzerContext(dir.FullName, new ProjectTechStack(true, true, true, false, false, "dotnet-legacy"), []), CancellationToken.None);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task Analyzer_Net8_IsNearEolBefore_AndCriticalEolAfter_TheSupportEndDate()
    {
        var before = await ScanAsync("net8.0", new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal("QD-LEGACY-EOL-002", Assert.Single(before).RuleId);

        var after = await ScanAsync("net8.0", new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero));
        var finding = Assert.Single(after);
        Assert.Equal("QD-LEGACY-EOL-001", finding.RuleId);
        Assert.Equal(Severity.Critical, finding.Severity);
        Assert.Contains("net8.0", finding.Title);
    }

    [Fact]
    public async Task Analyzer_CurrentLts_IsCleanToday_AndWarnsOnlyInItsLastYear()
    {
        Assert.Empty(await ScanAsync("net10.0", new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal("QD-LEGACY-EOL-002", Assert.Single(await ScanAsync("net10.0", new DateTimeOffset(2027, 12, 1, 0, 0, 0, TimeSpan.Zero))).RuleId);
    }

    [Fact]
    public async Task Analyzer_NetCoreApp31_IsAlwaysEol_AndUnknownFutureVersionsAreIgnored()
    {
        Assert.Equal("QD-LEGACY-EOL-001", Assert.Single(await ScanAsync("netcoreapp3.1", new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero))).RuleId);
        Assert.Empty(await ScanAsync("net42.0", new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero)));
    }
}
