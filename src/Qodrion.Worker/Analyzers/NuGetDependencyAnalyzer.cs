using System.Xml.Linq;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-DEP-001/002, QD-LEGACY-DEP-001 — NuGet paket envanteri,
/// packages.config tespiti, statik (küçük/genişletilebilir) outdated ve
/// vulnerable paket listeleriyle eşleştirme. QODR-0112 — canlı OSV.dev
/// sorgusu artık opt-in olarak destekleniyor (bkz. `CveLookupOptions`,
/// varsayılan kapalı); etkinse taranan tüm benzersiz paketler için TEK
/// bir batch sorgu yapılır ve sonuçlar `QD-DOTNET-DEP-003` bulgusu
/// olarak eklenir — statik listeyle karıştırılmaz. Sorgu başarısız
/// olursa (ağ hatası/timeout) sessizce atlanır; statik liste bulguları
/// hiçbir zaman etkilenmez (fail-open, "local-first" ilkesiyle tutarlı).
/// </summary>
public class NuGetDependencyAnalyzer(bool enableLiveLookup = false, IOsvVulnerabilityClient? osvClient = null) : IAnalyzer
{
    /// <summary>QODR-0168 — izole (child-process) çalıştırmada aynı yapılandırmanın çocukta yeniden kurulabilmesi için.</summary>
    public bool LiveLookupEnabled => enableLiveLookup;

    public string Name => "NuGetDependencyAnalyzer";
    public string Version => "1.1.0";

    /// <summary>
    /// Örnek/genişletilebilir liste. "Microsoft.OpenApi" 2.0.0 girdisi,
    /// bu projenin kendi Sprint 0 çalışmasında NuGet'in resmi
    /// vulnerability veritabanı (GHSA-v5pm-xwqc-g5wc) tarafından fiilen
    /// işaretlenmiş, doğrulanmış gerçek bir örnektir.
    /// </summary>
    private static readonly HashSet<(string PackageId, string Version)> KnownVulnerablePackages = new()
    {
        ("Microsoft.OpenApi", "2.0.0"),
    };

    /// <summary>Paket adı → bu sürümün altı "outdated" kabul edilir (örnek/genişletilebilir).</summary>
    private static readonly Dictionary<string, Version> MinimumRecommendedVersions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Newtonsoft.Json"] = new Version(13, 0, 0),
    };

    public bool CanAnalyze(ProjectTechStack techStack) => true;

    public async Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);

        // (paket, sürüm) -> ilk görüldüğü dosya (canlı sorgu bulgusunun FilePath'i için).
        var seenPackages = new Dictionary<(string Id, string VersionText), string>();

        var allFiles = FileSystemWalker.EnumerateFiles(context.RootPath, ignored).ToList();

        // QODR-0179 — Central Package Management: Directory.Packages.props içindeki PackageVersion'lar, sürümsüz PackageReference'lara yakın üst dizinden çözülür.
        var centralVersions = allFiles
            .Where(f => Path.GetFileName(f).Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => Path.GetDirectoryName(Path.GetFullPath(f))!, ParseCentralPackageVersions, StringComparer.OrdinalIgnoreCase);

        foreach (var file in allFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(file);

            if (fileName.Equals("packages.config", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(CreateFinding("QD-LEGACY-DEP-001", FindingCategory.Legacy, Severity.Medium, file,
                    "packages.config kullanımı devam ediyor; PackageReference formatına geçilmemiş."));

                foreach (var package in ParsePackagesConfig(file))
                {
                    EvaluatePackage(package, file, findings);
                    seenPackages.TryAdd(package, file);
                }
            }
            else if (fileName.Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (id, version) in centralVersions[Path.GetDirectoryName(Path.GetFullPath(file))!])
                {
                    EvaluatePackage((id, version), file, findings);
                    if (!IsFloatingVersion(version))
                    {
                        seenPackages.TryAdd((id, version), file);
                    }
                }
            }
            else if (fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var package in ParsePackageReferences(file, ResolveCentralVersions(file, centralVersions)))
                {
                    // Merkezî sürümden gelen paketler Directory.Packages.props üzerinde zaten değerlendirildi; burada yalnızca csproj'da yazılı olanlar.
                    EvaluatePackage(package.Package, file, findings, skipFloating: package.FromCentral);
                    if (!IsFloatingVersion(package.Package.VersionText))
                    {
                        seenPackages.TryAdd(package.Package, file);
                    }
                }
            }
        }

        if (enableLiveLookup && seenPackages.Count > 0)
        {
            await EvaluateLiveVulnerabilitiesAsync(seenPackages, findings, cancellationToken);
        }

        return findings;
    }

    private async Task EvaluateLiveVulnerabilitiesAsync(
        Dictionary<(string Id, string VersionText), string> seenPackages, List<Finding> findings, CancellationToken cancellationToken)
    {
        try
        {
            var client = osvClient ?? new OsvVulnerabilityClient(new HttpClient());
            var queries = seenPackages.Keys.Select(p => (p.Id, p.VersionText)).ToList();
            var vulnerabilities = await client.QueryVulnerabilitiesAsync(queries, cancellationToken);

            foreach (var ((id, versionText), vulnIds) in vulnerabilities)
            {
                var file = seenPackages[(id, versionText)];
                findings.Add(CreateFinding("QD-DOTNET-DEP-003", FindingCategory.ConfigDependency, Severity.Critical, file,
                    $"OSV.dev'e göre bilinen zafiyet: {id} {versionText} ({string.Join(", ", vulnIds)})."));
            }
        }
        catch (Exception)
        {
            // Canlı sorgu opt-in ve fail-open: ağ hatası/timeout, statik liste
            // bulgularını hiçbir şekilde etkilemez, yalnızca canlı bulgular eksik kalır.
        }
    }

    /// <summary>QODR-0179 — DEP-004: <c>*</c> joker ya da açık uçlu aralık (<c>[1.0,)</c>): derleme tekrarlanabilir değil, zafiyetli sürüm kendiliğinden gelebilir.</summary>
    internal static bool IsFloatingVersion(string versionText) =>
        versionText.Contains('*') || (versionText.TrimEnd().EndsWith(",)", StringComparison.Ordinal));

    private void EvaluatePackage((string Id, string VersionText) package, string file, List<Finding> findings, bool skipFloating = false)
    {
        if (!skipFloating && IsFloatingVersion(package.VersionText))
        {
            findings.Add(CreateFinding("QD-DOTNET-DEP-004", FindingCategory.ConfigDependency, Severity.Medium, file,
                $"Sabitlenmemiş paket sürümü: {package.Id} {package.VersionText} (joker/açık uçlu aralık; derleme tekrarlanabilir değil)."));
            return;
        }

        if (KnownVulnerablePackages.Contains((package.Id, package.VersionText)))
        {
            findings.Add(CreateFinding("QD-DOTNET-DEP-002", FindingCategory.ConfigDependency, Severity.Critical, file,
                $"Bilinen güvenlik açığı olan paket: {package.Id} {package.VersionText}."));
        }

        if (MinimumRecommendedVersions.TryGetValue(package.Id, out var minVersion)
            && System.Version.TryParse(package.VersionText, out var actualVersion)
            && actualVersion < minVersion)
        {
            findings.Add(CreateFinding("QD-DOTNET-DEP-001", FindingCategory.ConfigDependency, Severity.High, file,
                $"Outdated paket: {package.Id} {package.VersionText} (önerilen minimum: {minVersion})."));
        }
    }

    private static IEnumerable<(string Id, string VersionText)> ParsePackagesConfig(string file)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Load(file);
        }
        catch (Exception)
        {
            yield break;
        }

        foreach (var package in doc.DescendantsLocal("package"))
        {
            var id = (string?)package.Attribute("id");
            var version = (string?)package.Attribute("version");
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(version))
            {
                yield return (id, version);
            }
        }
    }

    private static Dictionary<string, string> ParseCentralPackageVersions(string file)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in XDocument.Load(file).DescendantsLocal("PackageVersion"))
            {
                var id = (string?)entry.Attribute("Include");
                var version = (string?)entry.Attribute("Version") ?? entry.ElementLocal("Version")?.Value;
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(version))
                {
                    result[id] = version;
                }
            }
        }
        catch (Exception)
        {
            // bozuk props: merkezî sürüm çözümlenemez, ilgili paketler atlanır
        }

        return result;
    }

    /// <summary>csproj'dan başlayarak en yakın üst dizindeki Directory.Packages.props sürümleri (yoksa boş).</summary>
    private static Dictionary<string, string> ResolveCentralVersions(string csproj, Dictionary<string, Dictionary<string, string>> centralByDirectory)
    {
        for (var dir = Path.GetDirectoryName(Path.GetFullPath(csproj)); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (centralByDirectory.TryGetValue(dir, out var versions))
            {
                return versions;
            }
        }

        return [];
    }

    private static IEnumerable<((string Id, string VersionText) Package, bool FromCentral)> ParsePackageReferences(string file, Dictionary<string, string> central)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Load(file);
        }
        catch (Exception)
        {
            yield break;
        }

        foreach (var reference in doc.DescendantsLocal("PackageReference"))
        {
            var id = (string?)reference.Attribute("Include");
            var version = (string?)reference.Attribute("Version") ?? reference.ElementLocal("Version")?.Value;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(version))
            {
                yield return ((id, version), false);
            }
            else if (central.TryGetValue(id, out var centralVersion))
            {
                var overrideVersion = (string?)reference.Attribute("VersionOverride");
                yield return (overrideVersion is { Length: > 0 } ? (id, overrideVersion) : (id, centralVersion), overrideVersion is not { Length: > 0 });
            }
        }
    }

    private Finding CreateFinding(string ruleId, FindingCategory category, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: category,
        Severity: severity,
        Confidence: Confidence.High,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "dependency",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: ruleId == "QD-LEGACY-DEP-001"
            ? "packages.config'ten PackageReference formatına geçiş değerlendirilebilir."
            : "Paketi güncel/güvenli bir sürüme yükseltin.");
}
