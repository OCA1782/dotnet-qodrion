using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Qodrion.Worker.BuildTest;

/// <summary>QODR-0173 — dotnet build/test çıktılarının (MSBuild özeti, TRX, Cobertura) saf ayrıştırıcıları.</summary>
public static partial class BuildTestParsers
{
    [GeneratedRegex(@"^\s*(\d+)\s+Error\(s\)", RegexOptions.Multiline)]
    private static partial Regex ErrorCountPattern();

    [GeneratedRegex(@"^\s*(\d+)\s+Warning\(s\)", RegexOptions.Multiline)]
    private static partial Regex WarningCountPattern();

    /// <summary>MSBuild özet satırları ("N Error(s)", "N Warning(s)"; dil İngilizce zorlanır). Bulunamazsa 0.</summary>
    public static (int Errors, int Warnings) ParseBuildSummary(string output) =>
        (LastCount(ErrorCountPattern(), output), LastCount(WarningCountPattern(), output));

    private static int LastCount(Regex pattern, string output)
    {
        var matches = pattern.Matches(output);
        return matches.Count == 0 ? 0 : int.Parse(matches[^1].Groups[1].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>TRX'in <c>ResultSummary/Counters</c> öğesinden toplamlar; öğe yoksa null.</summary>
    public static TestRunSummary? ParseTrx(string trxXml)
    {
        XDocument doc;
        try
        {
            doc = SafeParse(trxXml);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        var counters = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Counters");
        if (counters is null)
        {
            return null;
        }

        int Read(string name) => int.TryParse((string?)counters.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

        var total = Read("total");
        var passed = Read("passed");
        var failed = Read("failed") + Read("error") + Read("timeout") + Read("aborted");
        // executed < total => koşulmayan (skipped/notExecuted) testler.
        var skipped = Math.Max(0, total - passed - failed);
        return new TestRunSummary(total, passed, failed, skipped);
    }

    /// <summary>
    /// Güvenilmeyen (taranan koddan üretilmiş) XML için güvenli ayrıştırma: DTD YOK SAYILIR (coverlet Cobertura çıktısı DOCTYPE içerir;
    /// <c>XDocument.Parse</c> varsayılanı bunu reddeder) ve hiçbir dış kaynak çözümlenmez (XXE/SSRF yok).
    /// </summary>
    private static XDocument SafeParse(string xml)
    {
        using var reader = System.Xml.XmlReader.Create(
            new StringReader(xml), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null });
        return XDocument.Load(reader);
    }

    public static TestRunSummary Sum(IEnumerable<TestRunSummary> parts) =>
        parts.Aggregate(new TestRunSummary(0, 0, 0, 0),
            (acc, p) => new TestRunSummary(acc.Total + p.Total, acc.Passed + p.Passed, acc.Failed + p.Failed, acc.Skipped + p.Skipped));

    /// <summary>Cobertura kökündeki (<c>lines-covered</c>, <c>lines-valid</c>); alanlar yoksa <c>line-rate</c> ile geçerli satırlar yaklaşıklanamaz → null.</summary>
    public static (long Covered, long Valid)? ParseCobertura(string coberturaXml)
    {
        XDocument doc;
        try
        {
            doc = SafeParse(coberturaXml);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        var root = doc.Root;
        if (root is null ||
            !long.TryParse((string?)root.Attribute("lines-covered"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var covered) ||
            !long.TryParse((string?)root.Attribute("lines-valid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var valid))
        {
            return null;
        }

        return (covered, valid);
    }

    /// <summary>Birden çok Cobertura raporunun birleşik satır kapsamı (%, 1 ondalık); geçerli satır yoksa null.</summary>
    public static double? CombineCoverage(IEnumerable<(long Covered, long Valid)> reports)
    {
        long covered = 0, valid = 0;
        foreach (var (c, v) in reports)
        {
            covered += c;
            valid += v;
        }

        return valid == 0 ? null : Math.Round(100.0 * covered / valid, 1);
    }

    /// <summary>Çıktının sonunu (sınırlı uzunlukta) döner; çalışma klasörü yolu maskelenir (clone/temp yolları sızmaz).</summary>
    public static string Tail(string output, int maxChars, params string[] pathsToMask)
    {
        var text = output;
        foreach (var path in pathsToMask.Where(p => !string.IsNullOrEmpty(p)).OrderByDescending(p => p.Length))
        {
            text = text.Replace(path, "<workdir>", StringComparison.OrdinalIgnoreCase);
        }

        text = text.Trim();
        return text.Length <= maxChars ? text : "…" + text[^maxChars..];
    }
}
