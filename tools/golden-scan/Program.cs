using System.Text.Json;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Orchestration;

// Golden scan: bir "fixture kökü"ndeki her alt klasörü (her biri ayrı bir proje) varsayılan analizörlerle tarar,
// normalize edilmiş sonucu golden dosyayla karşılaştırır (--check) ya da yeniden yazar (--update).
// Kullanım: bkz. README.md
return await GoldenScan.RunAsync(args);

internal static class GoldenScan
{
    private const string DefaultDate = "2026-12-04";

    public static async Task<int> RunAsync(string[] args)
    {
        string? fixtures = null;
        string golden = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "expected.json");
        var mode = "check";
        var date = DefaultDate;
        string? only = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--update": mode = "update"; break;
                case "--check": mode = "check"; break;
                case "--print": mode = "print"; break;
                case "--golden": golden = args[++i]; break;
                case "--today": date = args[++i]; break;
                case "--only": only = args[++i]; break;
                case "-h" or "--help": Console.WriteLine(Usage); return 0;
                default: fixtures ??= args[i]; break;
            }
        }

        if (fixtures is null || !Directory.Exists(fixtures))
        {
            Console.Error.WriteLine("Fixture kökü verilmedi veya bulunamadı.\n" + Usage);
            return 2;
        }

        golden = Path.GetFullPath(golden);
        var today = DateOnly.Parse(date);
        var clock = new FixedTimeProvider(new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        var analyzers = BuildAnalyzers(clock);

        var actual = new SortedDictionary<string, ProjectResult>(StringComparer.Ordinal);
        foreach (var dir in Directory.GetDirectories(fixtures).OrderBy(d => d, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('.') || (only is not null && !name.StartsWith(only, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var r = await ScanOrchestrator.RunAsync(dir, null, analyzers);
            var rows = r.Findings
                .Select(f => new Row(
                    f.RuleId,
                    f.Severity.ToString(),
                    // Dosya sırasına bağlı (nondeterministik çıpa) kural: yalnız sayı karşılaştırılır.
                    f.RuleId == "QD-DOTNET-ARCH-005" ? "<any-project-in-cycle>" : Path.GetRelativePath(dir, f.FilePath).Replace('\\', '/'),
                    f.RuleId == "QD-DOTNET-SEC-001" ? f.LineStart : null))
                .OrderBy(x => x.RuleId, StringComparer.Ordinal)
                .ThenBy(x => x.File, StringComparer.Ordinal)
                .ThenBy(x => x.Line)
                .ToList();
            actual[name] = new ProjectResult(r.Supported, r.Reason, r.FailedAnalyzers.OrderBy(x => x, StringComparer.Ordinal).ToList(), rows);
        }

        var doc = new GoldenDocument(date, actual);
        var json = JsonSerializer.Serialize(doc, JsonOptions);

        if (mode == "print")
        {
            Console.WriteLine(json);
            return 0;
        }

        if (mode == "update")
        {
            if (only is not null && File.Exists(golden))
            {
                var existing = JsonSerializer.Deserialize<GoldenDocument>(File.ReadAllText(golden), JsonOptions)!;
                foreach (var kv in actual)
                {
                    existing.Projects[kv.Key] = kv.Value;
                }

                doc = new GoldenDocument(existing.ReferenceDate, new SortedDictionary<string, ProjectResult>(existing.Projects, StringComparer.Ordinal));
                json = JsonSerializer.Serialize(doc, JsonOptions);
            }

            File.WriteAllText(golden, json + "\n");
            Console.WriteLine($"Golden güncellendi: {golden} ({actual.Count} proje, {actual.Values.Sum(p => p.Findings.Count)} bulgu)");
            return 0;
        }

        if (!File.Exists(golden))
        {
            Console.Error.WriteLine($"Golden dosya yok: {golden}. Önce --update çalıştırın.");
            return 2;
        }

        var expected = JsonSerializer.Deserialize<GoldenDocument>(File.ReadAllText(golden), JsonOptions)!;
        if (expected.ReferenceDate != date)
        {
            Console.Error.WriteLine($"UYARI: golden referans tarihi {expected.ReferenceDate}, --today {date}; EOL sonuçları farklı olabilir.");
        }

        var diffs = Compare(expected.Projects, actual, only);
        if (diffs.Count == 0)
        {
            Console.WriteLine($"OK: {actual.Count} proje golden ile birebir eşleşti ({actual.Values.Sum(p => p.Findings.Count)} bulgu).");
            return 0;
        }

        Console.Error.WriteLine($"FARK: {diffs.Count} satır");
        foreach (var d in diffs)
        {
            Console.Error.WriteLine(d);
        }

        return 1;
    }

    private static List<string> Compare(IDictionary<string, ProjectResult> expected, IDictionary<string, ProjectResult> actual, string? only)
    {
        var diffs = new List<string>();
        foreach (var name in expected.Keys.Union(actual.Keys).OrderBy(x => x, StringComparer.Ordinal))
        {
            if (only is not null && !name.StartsWith(only, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!actual.TryGetValue(name, out var a)) { diffs.Add($"[{name}] golden'da var, fixture klasöründe yok"); continue; }
            if (!expected.TryGetValue(name, out var e)) { diffs.Add($"[{name}] fixture'da var, golden'da yok (--update?)"); continue; }

            if (e.Supported != a.Supported || e.Reason != a.Reason)
            {
                diffs.Add($"[{name}] Supported/Reason: beklenen {e.Supported}/{e.Reason}, gerçek {a.Supported}/{a.Reason}");
            }

            if (!e.FailedAnalyzers.SequenceEqual(a.FailedAnalyzers))
            {
                diffs.Add($"[{name}] FailedAnalyzers: beklenen [{string.Join(",", e.FailedAnalyzers)}], gerçek [{string.Join(",", a.FailedAnalyzers)}]");
            }

            var exp = e.Findings.GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count());
            var act = a.Findings.GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count());
            foreach (var key in exp.Keys.Union(act.Keys).OrderBy(k => k.RuleId, StringComparer.Ordinal).ThenBy(k => k.File, StringComparer.Ordinal))
            {
                exp.TryGetValue(key, out var ec);
                act.TryGetValue(key, out var ac);
                if (ec != ac)
                {
                    var tag = ac > ec ? "FAZLA" : "EKSİK";
                    diffs.Add($"[{name}] {tag}: {key.RuleId} {key.Severity} {key.File}{(key.Line is null ? "" : ":" + key.Line)} (beklenen {ec}, gerçek {ac})");
                }
            }
        }

        return diffs;
    }

    // ScanOrchestrator.DefaultAnalyzers ile aynı sıra/küme; tek fark LegacyDotNetAnalyzer'a sabit saat verilmesi
    // (EOL sınıflandırması tarihe duyarlı). DefaultAnalyzers değişirse burası da güncellenmelidir.
    private static IReadOnlyList<IAnalyzer> BuildAnalyzers(TimeProvider clock) =>
    [
        new GitleaksSecretScanner(),
        new ConfigSecurityAnalyzer(),
        new NuGetDependencyAnalyzer(),
        new LegacyDotNetAnalyzer(clock),
        new RoslynArchitectureAnalyzer(),
        new SecurityAnalyzer(),
        new DockerfileAnalyzer(),
        new TestDiscoveryAnalyzer(),
        new MaintainabilityAnalyzer(),
        new CiCdAnalyzer(),
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private const string Usage = """
        Kullanım: dotnet run --project tools/golden-scan -- <fixtureKökü> [--check|--update|--print] [--golden <dosya>] [--today yyyy-MM-dd] [--only <önek>]
          --check   (varsayılan) taramayı golden (expected.json) ile karşılaştırır; fark varsa çıkış kodu 1
          --update  golden'ı güncel sonuçla yeniden yazar (--only ile yalnız eşleşen projeler)
          --print   normalize sonucu stdout'a yazar
          --today   EOL sınıflandırması için sabit tarih (varsayılan 2026-12-04)
        """;
}

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal sealed record Row(string RuleId, string Severity, string File, int? Line);

internal sealed record ProjectResult(bool Supported, string? Reason, List<string> FailedAnalyzers, List<Row> Findings);

internal sealed class GoldenDocument
{
    public string ReferenceDate { get; set; } = "";
    public SortedDictionary<string, ProjectResult> Projects { get; set; } = new(StringComparer.Ordinal);

    public GoldenDocument() { }

    public GoldenDocument(string referenceDate, SortedDictionary<string, ProjectResult> projects)
    {
        ReferenceDate = referenceDate;
        Projects = projects;
    }
}
