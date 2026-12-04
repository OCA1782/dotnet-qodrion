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
    public string Version => "1.0.0";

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

        foreach (var file in FileSystemWalker.EnumerateFiles(context.RootPath, ignored))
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
            else if (fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var package in ParsePackageReferences(file))
                {
                    EvaluatePackage(package, file, findings);
                    seenPackages.TryAdd(package, file);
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

    private void EvaluatePackage((string Id, string VersionText) package, string file, List<Finding> findings)
    {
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

        foreach (var package in doc.Descendants("package"))
        {
            var id = (string?)package.Attribute("id");
            var version = (string?)package.Attribute("version");
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(version))
            {
                yield return (id, version);
            }
        }
    }

    private static IEnumerable<(string Id, string VersionText)> ParsePackageReferences(string file)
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

        foreach (var reference in doc.Descendants("PackageReference"))
        {
            var id = (string?)reference.Attribute("Include");
            var version = (string?)reference.Attribute("Version") ?? reference.Element("Version")?.Value;
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(version))
            {
                yield return (id, version);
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
