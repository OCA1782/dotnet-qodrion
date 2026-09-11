using System.Xml.Linq;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-DEP-001/002, QD-LEGACY-DEP-001 — NuGet paket envanteri,
/// packages.config tespiti, statik (küçük/genişletilebilir) outdated ve
/// vulnerable paket listeleriyle eşleştirme. Canlı NVD/NuGet Advisory
/// API sorgusu MVP kapsamı dışıdır (bkz. QODR-0011 teknik notu).
/// </summary>
public class NuGetDependencyAnalyzer : IAnalyzer
{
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

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);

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
                }
            }
            else if (fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var package in ParsePackageReferences(file))
                {
                    EvaluatePackage(package, file, findings);
                }
            }
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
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
