using System.Text.RegularExpressions;
using System.Xml.Linq;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-TEST-001/002/005. 003 (kritik iş akışı testi) ve 004 (CI'da
/// çalışma sinyali) risk modeli/runtime sinyali gerektirdiği için Sprint
/// 3+'a bırakıldı (bkz. QODR-0019 kapsam notu).
/// </summary>
public partial class TestDiscoveryAnalyzer : IAnalyzer
{
    public string Name => "TestDiscoveryAnalyzer";
    public string Version => "1.0.0";

    private static readonly string[] TestFrameworkPackages = ["xunit", "nunit", "mstest.testframework", "microsoft.net.test.sdk"];
    private static readonly string[] CoveragePackages = ["coverlet.collector", "coverlet.msbuild"];

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasCsProj;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);
        var allFiles = FileSystemWalker.EnumerateFiles(context.RootPath, ignored).ToList();

        var csprojFiles = allFiles.Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).ToList();
        var testProjects = csprojFiles.Where(IsTestProject).ToList();

        if (testProjects.Count == 0)
        {
            findings.Add(CreateFinding("QD-DOTNET-TEST-001", Severity.Medium, context.RootPath,
                "Test projesi bulunamadı."));
        }
        else
        {
            var hasCoverageTool = testProjects.Any(HasCoveragePackage);
            if (!hasCoverageTool)
            {
                findings.Add(CreateFinding("QD-DOTNET-TEST-005", Severity.Low, testProjects[0],
                    "Test coverage aracı (coverlet vb.) yapılandırılmamış."));
            }

            // QODR-0121 — en az bir test projesi var ama hiçbiri integration
            // test gibi görünmüyor (ad/yol "Integration" içermiyor). Hiç test
            // projesi yoksa bu kontrol atlanır — TEST-001 zaten o durumu kapsıyor.
            var hasIntegrationTestProject = testProjects.Any(p =>
                p.Contains("Integration", StringComparison.OrdinalIgnoreCase));
            if (!hasIntegrationTestProject)
            {
                findings.Add(CreateFinding("QD-DOTNET-TEST-003", Severity.Medium, testProjects[0],
                    "Integration test projesi bulunamadı (yalnızca unit test projeleri mevcut)."));
            }
        }

        // QODR-0121 — CI dosyaları var ama hiçbiri test çalıştırma adımı
        // içermiyor. Hiç CI dosyası yoksa bu kontrol atlanır (bkz. CiCdAnalyzer'daki
        // aynı çerçeve: "CI var ama adım eksik", "hiç CI yok" ayrı bir kural değil).
        var ciConfigFiles = CiConfigFileHelper.FindCiConfigFiles(context.RootPath, ignored);
        if (ciConfigFiles.Count > 0 && !CiConfigFileHelper.AnyFileContainsAnyMarker(ciConfigFiles, CiConfigFileHelper.TestRunMarkers))
        {
            findings.Add(CreateFinding("QD-DOTNET-TEST-004", Severity.Medium, ciConfigFiles[0],
                "CI pipeline'ında test çalıştırma adımı (dotnet test/vstest) tespit edilemedi."));
        }

        var serviceFiles = allFiles
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !f.Contains(".Tests", StringComparison.OrdinalIgnoreCase))
            .Select(f => new { File = f, ClassName = ServiceClassPattern().Match(Path.GetFileName(f)) })
            .Where(x => x.ClassName.Success)
            .ToList();

        var testFileNames = allFiles
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => n is not null)
            .Select(n => n!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var service in serviceFiles)
        {
            var serviceName = service.ClassName.Groups["name"].Value;
            var expectedTestName = $"{serviceName}Tests";
            if (!testFileNames.Contains(expectedTestName))
            {
                findings.Add(CreateFinding("QD-DOTNET-TEST-002", Severity.Medium, service.File,
                    $"Public service '{serviceName}' için karşılık gelen test dosyası ('{expectedTestName}.cs') bulunamadı."));
            }
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private static bool IsTestProject(string csprojPath)
    {
        var fileName = Path.GetFileNameWithoutExtension(csprojPath);
        if (fileName.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("Tests", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return HasAnyPackage(csprojPath, TestFrameworkPackages);
    }

    private static bool HasCoveragePackage(string csprojPath) => HasAnyPackage(csprojPath, CoveragePackages);

    private static bool HasAnyPackage(string csprojPath, string[] packageNameMarkers)
    {
        try
        {
            var doc = XDocument.Load(csprojPath);
            return doc.DescendantsLocal("PackageReference").Any(p =>
            {
                var include = (string?)p.Attribute("Include") ?? string.Empty;
                return packageNameMarkers.Any(marker => include.Contains(marker, StringComparison.OrdinalIgnoreCase));
            });
        }
        catch (Exception)
        {
            return false;
        }
    }

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.Test,
        Severity: severity,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "structural",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "Test skeleton oluşturun; coverlet gibi bir coverage aracı ekleyin.");

    [GeneratedRegex(@"^(?<name>\w+Service)\.cs$")]
    private static partial Regex ServiceClassPattern();
}
