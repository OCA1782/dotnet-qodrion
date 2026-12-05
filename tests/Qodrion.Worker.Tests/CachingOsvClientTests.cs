using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using Qodrion.Worker.Analyzers;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0169 — OSV varsayılan AÇIK + diskte çevrimdışı önbellek + opt-out.</summary>
public class CachingOsvClientTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qodrion-osv-").FullName;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class FakeOsv : IOsvVulnerabilityClient
    {
        public List<IReadOnlyCollection<(string PackageId, string Version)>> Calls { get; } = [];
        public Dictionary<(string, string), IReadOnlyList<string>> Vulns { get; } = [];
        public bool Offline { get; set; }

        public Task<IReadOnlyDictionary<(string PackageId, string Version), IReadOnlyList<string>>> QueryVulnerabilitiesAsync(
            IReadOnlyCollection<(string PackageId, string Version)> packages, CancellationToken cancellationToken)
        {
            Calls.Add(packages.ToList());
            if (Offline)
            {
                throw new HttpRequestException("ağ yok");
            }

            IReadOnlyDictionary<(string PackageId, string Version), IReadOnlyList<string>> result =
                packages.Where(Vulns.ContainsKey).ToDictionary(p => p, p => Vulns[p]);
            return Task.FromResult(result);
        }
    }

    private CachingOsvVulnerabilityClient Client(IOsvVulnerabilityClient inner, int ttlHours = 24) => new(inner, _dir, TimeSpan.FromHours(ttlHours), _clock);

    private static readonly (string, string) Vulnerable = ("Newtonsoft.Json", "9.0.1");
    private static readonly (string, string) Clean = ("Serilog", "4.0.0");

    [Fact]
    public async Task FreshCache_AvoidsTheNetwork_AndKeepsCleanPackagesCachedToo()
    {
        var inner = new FakeOsv();
        inner.Vulns[Vulnerable] = ["GHSA-aaaa"];
        var client = Client(inner);

        var first = await client.QueryVulnerabilitiesAsync([Vulnerable, Clean], CancellationToken.None);
        var second = await client.QueryVulnerabilitiesAsync([Vulnerable, Clean], CancellationToken.None);

        Assert.Single(inner.Calls);                                   // ikinci sorgu ağa gitmedi
        Assert.Equal(["GHSA-aaaa"], first[Vulnerable]);
        Assert.Equal(["GHSA-aaaa"], second[Vulnerable]);
        Assert.False(second.ContainsKey(Clean));                      // zafiyetsiz paket de önbellekte ("temiz" bilgisi)
    }

    [Fact]
    public async Task OnlyMissingOrExpiredPackagesAreQueried()
    {
        var inner = new FakeOsv();
        var client = Client(inner);
        await client.QueryVulnerabilitiesAsync([Vulnerable], CancellationToken.None);

        await client.QueryVulnerabilitiesAsync([Vulnerable, Clean], CancellationToken.None);

        Assert.Equal([Clean], inner.Calls[1]);
        _clock.Advance(TimeSpan.FromHours(25));
        await client.QueryVulnerabilitiesAsync([Vulnerable, Clean], CancellationToken.None);
        Assert.Equal(2, inner.Calls[2].Count);                        // TTL doldu: ikisi de yenilenir
    }

    [Fact]
    public async Task Offline_UsesStaleEntries_AndSkipsUnknownPackages_WithoutThrowing()
    {
        var inner = new FakeOsv();
        inner.Vulns[Vulnerable] = ["GHSA-aaaa"];
        var client = Client(inner);
        await client.QueryVulnerabilitiesAsync([Vulnerable], CancellationToken.None);
        _clock.Advance(TimeSpan.FromDays(10));
        inner.Offline = true;

        var result = await client.QueryVulnerabilitiesAsync([Vulnerable, ("Never.Seen", "1.0.0")], CancellationToken.None);

        Assert.Equal(["GHSA-aaaa"], result[Vulnerable]);              // eski kayıt (stale-if-error)
        Assert.False(result.ContainsKey(("Never.Seen", "1.0.0")));    // kaydı yok: atlanır
    }

    [Fact]
    public async Task FailedQueries_AreNeverCached()
    {
        var inner = new FakeOsv { Offline = true };
        var client = Client(inner);

        await client.QueryVulnerabilitiesAsync([Vulnerable], CancellationToken.None);
        Assert.Empty(Directory.GetFiles(_dir));                       // hata önbelleğe "temiz" diye yazılmaz

        inner.Offline = false;
        inner.Vulns[Vulnerable] = ["GHSA-bbbb"];
        Assert.Equal(["GHSA-bbbb"], (await client.QueryVulnerabilitiesAsync([Vulnerable], CancellationToken.None))[Vulnerable]);
    }

    [Fact]
    public async Task CorruptCacheFiles_AreTreatedAsMissing()
    {
        var inner = new FakeOsv();
        inner.Vulns[Vulnerable] = ["GHSA-aaaa"];
        var client = Client(inner);
        await client.QueryVulnerabilitiesAsync([Vulnerable], CancellationToken.None);
        foreach (var file in Directory.GetFiles(_dir))
        {
            File.WriteAllText(file, "{{{ bozuk");
        }

        var result = await client.QueryVulnerabilitiesAsync([Vulnerable], CancellationToken.None);

        Assert.Equal(["GHSA-aaaa"], result[Vulnerable]);
        Assert.Equal(2, inner.Calls.Count);
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        var inner = new CancelingOsv(cts);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(inner).QueryVulnerabilitiesAsync([Vulnerable], cts.Token));
    }

    private sealed class CancelingOsv(CancellationTokenSource cts) : IOsvVulnerabilityClient
    {
        public Task<IReadOnlyDictionary<(string PackageId, string Version), IReadOnlyList<string>>> QueryVulnerabilitiesAsync(
            IReadOnlyCollection<(string PackageId, string Version)> packages, CancellationToken cancellationToken)
        {
            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public async Task CacheKeys_AreCaseInsensitiveOnThePackageId_AndOnlyHoldIdsAndVersions()
    {
        var inner = new FakeOsv();
        inner.Vulns[("Newtonsoft.Json", "9.0.1")] = ["GHSA-aaaa"];
        var client = Client(inner);
        await client.QueryVulnerabilitiesAsync([("Newtonsoft.Json", "9.0.1")], CancellationToken.None);

        await client.QueryVulnerabilitiesAsync([("newtonsoft.json", "9.0.1")], CancellationToken.None);

        Assert.Single(inner.Calls);
        var content = File.ReadAllText(Directory.GetFiles(_dir).Single());
        Assert.Contains("GHSA-aaaa", content);
        Assert.DoesNotContain("password", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LookupIsOnByDefault_WithADocumentedOptOut_AndSaneCacheDefaults()
    {
        var options = new CveLookupOptions();

        Assert.True(options.Enabled);
        Assert.Equal(24, options.CacheTtlHours);
        Assert.Null(options.CacheDirectory);
        Assert.EndsWith("qodrion-osv-cache", CachingOsvVulnerabilityClient.DefaultDirectory);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["CveLookup:Enabled"] = "false" }).Build();
        var bound = new CveLookupOptions();
        config.GetSection(CveLookupOptions.SectionName).Bind(bound);
        Assert.False(bound.Enabled);                                  // opt-out: CveLookup__Enabled=false
    }

    [Fact]
    public void CreateClient_WrapsTheNetworkClientWithTheCache()
    {
        using var http = new HttpClient();

        Assert.IsType<CachingOsvVulnerabilityClient>(new CveLookupOptions { CacheDirectory = _dir }.CreateClient(http));
    }
}
