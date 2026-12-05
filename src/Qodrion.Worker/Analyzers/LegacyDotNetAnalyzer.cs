using System.Text.RegularExpressions;
using System.Xml.Linq;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-LEGACY-EOL-001/002, QD-LEGACY-PATTERN-001/002 — v6.1 bölüm 6
/// (.NET sürüm matrisi) esas alınarak lifecycle sınıflandırması + WCF/
/// WebForms desen tespiti. Lifecycle registry bilinçli olarak statik bir
/// tablo olarak tutuldu (bkz. Ek B/v6.1: "güncellenebilir lifecycle
/// registry olarak tasarlanmalı" notu — bu, Sprint 2 kapsamında basit
/// tutuldu, ileride konfigüre edilebilir hale getirilebilir).
/// </summary>
public partial class LegacyDotNetAnalyzer : IAnalyzer
{
    public string Name => "LegacyDotNetAnalyzer";
    public string Version => "1.0.0";

    /// <summary>.NET Framework 4.0/4.5/4.5.1 ve 4.5.2/4.6/4.6.1 — destek dışı (v6.1 bölüm 6).</summary>
    private static readonly HashSet<string> EolClassicFrameworkVersions =
        new(StringComparer.OrdinalIgnoreCase) { "v4.0", "v4.5", "v4.5.1", "v4.5.2", "v4.6", "v4.6.1" };

    // QODR-0166 — modern .NET (Core 2/3, 5+) yaşam döngüsü artık TARİH DUYARLI: bkz. DotNetLifecycleRegistry.
    private readonly TimeProvider _time;

    public LegacyDotNetAnalyzer(TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// .NET Framework 4.6.2-4.8.1 — "Supported-but-legacy" (v6.1 bölüm 6):
    /// build garantisi yok, Windows Agent varsa deep semantic denenir
    /// (bkz. QODR-0057). Bu katman kasıtlı olarak EOL değildir (herhangi
    /// bir finding üretmez) — yalnızca Windows Agent tetikleme kararı
    /// için kullanılır (<see cref="HasSupportedButLegacyFramework"/>).
    /// </summary>
    private static readonly HashSet<string> SupportedButLegacyClassicFrameworkVersions =
        new(StringComparer.OrdinalIgnoreCase) { "v4.6.2", "v4.7", "v4.7.1", "v4.7.2", "v4.8", "v4.8.1" };

    /// <summary>
    /// QODR-0139 — SDK-style `.csproj` (`&lt;Project Sdk="Microsoft.NET.Sdk"&gt;`)
    /// .NET Framework hedeflerken klasik `&lt;TargetFrameworkVersion&gt;` yerine
    /// `&lt;TargetFramework&gt;net48&lt;/TargetFramework&gt;` (nokta YOK) sözdizimini
    /// kullanır — bu, giderek yaygınlaşan modern bir pattern'dir (ToolsVersion
    /// tabanlı eski formatın yerini alıyor). Bu tablo, bu monikerleri aynı
    /// klasik versiyon string'lerine eşler ki hem EOL hem "supported-but-legacy"
    /// sınıflandırması her iki sözdizimi için de aynı şekilde çalışsın.
    /// </summary>
    private static readonly Dictionary<string, string> SdkStyleClassicFrameworkMonikers =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["net40"] = "v4.0",
            ["net45"] = "v4.5",
            ["net451"] = "v4.5.1",
            ["net452"] = "v4.5.2",
            ["net46"] = "v4.6",
            ["net461"] = "v4.6.1",
            ["net462"] = "v4.6.2",
            ["net47"] = "v4.7",
            ["net471"] = "v4.7.1",
            ["net472"] = "v4.7.2",
            ["net48"] = "v4.8",
            ["net481"] = "v4.8.1",
        };

    /// <summary>
    /// QODR-0057 — repodaki herhangi bir `.csproj`'un .NET Framework
    /// 4.6.2-4.8.1 hedeflediğini (dolayısıyla Windows Agent build
    /// smoke-test'inin tetiklenmesi gerektiğini) tespit eder.
    /// </summary>
    public static bool HasSupportedButLegacyFramework(string rootPath, IEnumerable<string>? ignoreRules = null)
    {
        var ignored = FileSystemWalker.BuildIgnoreSet(ignoreRules);

        foreach (var file in FileSystemWalker.EnumerateFiles(rootPath, ignored))
        {
            if (!file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            XDocument doc;
            try
            {
                doc = XDocument.Load(file);
            }
            catch (Exception)
            {
                continue;
            }

            var classicVersion = doc.DescendantsLocal("TargetFrameworkVersion").FirstOrDefault()?.Value;
            if (!string.IsNullOrWhiteSpace(classicVersion) && SupportedButLegacyClassicFrameworkVersions.Contains(classicVersion))
            {
                return true;
            }

            var sdkStyleTargets = doc.DescendantsLocal("TargetFramework").Select(e => e.Value)
                .Concat(doc.DescendantsLocal("TargetFrameworks").Select(e => e.Value))
                .SelectMany(v => v.Split(';'))
                .Select(v => v.Trim());

            foreach (var target in sdkStyleTargets)
            {
                if (SdkStyleClassicFrameworkMonikers.TryGetValue(target, out var mappedVersion)
                    && SupportedButLegacyClassicFrameworkVersions.Contains(mappedVersion))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public bool CanAnalyze(ProjectTechStack techStack) => true;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);

        foreach (var file in FileSystemWalker.EnumerateFiles(context.RootPath, ignored))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // QODR-0117 — incremental scan: bkz. GitleaksSecretScanner'daki aynı yorum.
            if (context.ChangedFiles is not null && !context.ChangedFiles.Contains(file))
            {
                continue;
            }

            var fileName = Path.GetFileName(file);
            var extension = Path.GetExtension(file);

            if (extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                AnalyzeCsproj(file, findings);
            }
            else if (extension.Equals(".svc", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(CreateFinding("QD-LEGACY-PATTERN-001", Severity.Medium, file,
                    "WCF endpoint (.svc) tespit edildi; modern alternatif değerlendirmesi önerilir."));
            }
            else if (extension.Equals(".aspx", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(CreateFinding("QD-LEGACY-PATTERN-002", Severity.High, file,
                    "WebForms (.aspx) sayfa deseni tespit edildi; migration blocker olarak işaretlendi."));
            }
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private void AnalyzeCsproj(string file, List<Finding> findings)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Load(file);
        }
        catch (Exception)
        {
            return;
        }

        var classicVersion = doc.DescendantsLocal("TargetFrameworkVersion").FirstOrDefault()?.Value;
        if (!string.IsNullOrWhiteSpace(classicVersion) && EolClassicFrameworkVersions.Contains(classicVersion))
        {
            findings.Add(CreateFinding("QD-LEGACY-EOL-001", Severity.Critical, file,
                $"Proje, desteği sona ermiş .NET Framework {classicVersion} sürümünü hedefliyor."));
        }

        var sdkStyleTargets = doc.DescendantsLocal("TargetFramework").Select(e => e.Value)
            .Concat(doc.DescendantsLocal("TargetFrameworks").Select(e => e.Value))
            .SelectMany(v => v.Split(';'))
            .Select(v => v.Trim())
            .Where(v => v.Length > 0)
            .Distinct();

        foreach (var target in sdkStyleTargets)
        {
            EvaluateSdkStyleTarget(target, file, findings);
        }

        var hasWcfReference = doc.DescendantsLocal("PackageReference").Any(e =>
                ((string?)e.Attribute("Include"))?.Contains("ServiceModel", StringComparison.OrdinalIgnoreCase) == true)
            || doc.DescendantsLocal("Reference").Any(e =>
                ((string?)e.Attribute("Include"))?.Contains("System.ServiceModel", StringComparison.OrdinalIgnoreCase) == true);

        if (hasWcfReference)
        {
            findings.Add(CreateFinding("QD-LEGACY-PATTERN-001", Severity.Medium, file,
                "System.ServiceModel (WCF) referansı tespit edildi; modern alternatif değerlendirmesi önerilir."));
        }
    }

    private void EvaluateSdkStyleTarget(string target, string file, List<Finding> findings)
    {
        if (SdkStyleClassicFrameworkMonikers.TryGetValue(target, out var classicVersion))
        {
            if (EolClassicFrameworkVersions.Contains(classicVersion))
            {
                findings.Add(CreateFinding("QD-LEGACY-EOL-001", Severity.Critical, file,
                    $"Proje, desteği sona ermiş .NET Framework {classicVersion} ({target}) sürümünü hedefliyor."));
            }

            return;
        }

        var netMatch = NetVersionPattern().Match(target);
        var coreAppMatch = NetCoreAppVersionPattern().Match(target);

        int major;
        string label;
        if (netMatch.Success)
        {
            major = int.Parse(netMatch.Groups["major"].Value);
            label = target;
        }
        else if (coreAppMatch.Success)
        {
            major = int.Parse(coreAppMatch.Groups["major"].Value);
            label = target;
        }
        else
        {
            return;
        }

        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);
        switch (DotNetLifecycleRegistry.Classify(major, today))
        {
            case LifecycleState.EndOfSupport:
                findings.Add(CreateFinding("QD-LEGACY-EOL-001", Severity.Critical, file,
                    $"Proje, desteği sona ermiş {label} sürümünü hedefliyor."));
                break;
            case LifecycleState.NearEndOfSupport:
                findings.Add(CreateFinding("QD-LEGACY-EOL-002", Severity.Medium, file,
                    $"Proje, desteği yakında (12 ay içinde) sona erecek {label} sürümünü hedefliyor."));
                break;
        }
    }

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.Legacy,
        Severity: severity,
        Confidence: Confidence.High,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "config",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "Legacy Obsolescence Index ve modernizasyon roadmap'ine dahil edin.");

    [GeneratedRegex(@"^net(?<major>\d+)\.\d+$")]
    private static partial Regex NetVersionPattern();

    [GeneratedRegex(@"^netcoreapp(?<major>\d+)\.\d+$")]
    private static partial Regex NetCoreAppVersionPattern();
}
