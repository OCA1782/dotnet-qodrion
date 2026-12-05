using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Isolation;
using Qodrion.Worker.Orchestration;
using Xunit;
using Xunit.Abstractions;

namespace Qodrion.Worker.Tests.Corpus;

/// <summary>Etiketli korpusu bir kez açar ve taratır (testler arasında paylaşılır).</summary>
public sealed class CorpusRun : IDisposable
{
    public string Root { get; }
    public LabelSet Labels { get; }
    public Thresholds Thresholds { get; }
    public Dictionary<string, IReadOnlyList<Prediction>> Predictions { get; } = [];
    public Dictionary<string, long> ElapsedMs { get; } = [];
    public List<string> Problems { get; } = [];

    public CorpusRun()
    {
        var corpusDir = Path.Combine(AppContext.BaseDirectory, "Corpus");
        Labels = JsonSerializer.Deserialize<LabelSet>(File.ReadAllText(Path.Combine(corpusDir, "labels.json")), CorpusMetrics.Json)!;
        Thresholds = JsonSerializer.Deserialize<Thresholds>(File.ReadAllText(Path.Combine(corpusDir, "thresholds.json")), CorpusMetrics.Json)!;

        Root = Directory.CreateTempSubdirectory("qodrion-corpus-").FullName;
        ZipFile.ExtractToDirectory(Path.Combine(corpusDir, "for-qodrion.zip"), Root);

        var analyzers = Analyzers();
        // Isınma (JIT/soğuk başlangıç süre ölçümünü bozmasın): atılan, ölçülmeyen bir tarama.
        ScanOrchestrator.RunAsync(Path.Combine(Root, "P01_CleanBaseline"), null, analyzers, executor: new InProcessAnalyzerExecutor()).GetAwaiter().GetResult();

        foreach (var dir in Directory.GetDirectories(Root).OrderBy(d => d, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(dir);
            var sw = Stopwatch.StartNew();
            var result = ScanOrchestrator.RunAsync(dir, null, analyzers, executor: new InProcessAnalyzerExecutor()).GetAwaiter().GetResult();
            sw.Stop();
            ElapsedMs[name] = sw.ElapsedMilliseconds;

            if (!result.Supported)
            {
                // Desteklenmeyen proje hiç bulgu üretmez; etiketler 0 bulgu bekliyorsa (ör. temiz proje) sorun değil — rapora yazılır.
                Problems.Add($"{name}: tarama desteklenmedi ({result.Reason})");
            }

            if (result.HasPartialFailure)
            {
                Problems.Add($"{name}: başarısız analyzer(lar): {string.Join(", ", result.FailedAnalyzers)}");
            }

            // ARCH-005 (proje döngüsü) döngüdeki HERHANGİ bir proje dosyasına çıpalanabilir → tek "çıpa" anahtarı (golden-scan ile aynı normalizasyon).
            Predictions[name] = result.Findings
                .Select(f => new Prediction(f.RuleId, Anchor(dir, f), f.Severity.ToString()))
                .ToList();
        }
    }

    public const string AnyProjectInCycle = "<any-project-in-cycle>";

    public static string Anchor(string projectDir, Finding f) =>
        f.RuleId == "QD-DOTNET-ARCH-005" ? AnyProjectInCycle : Path.GetRelativePath(projectDir, f.FilePath).Replace('\\', '/');

    /// <summary>Deterministik analizör kümesi: sabit saat; makinede gitleaks olsa bile YALNIZCA yerleşik kural seti (ölçüm taşınabilir olsun).</summary>
    public static IReadOnlyList<IAnalyzer> Analyzers() =>
        ScanOrchestrator.DefaultAnalyzers
            .Select(a => a switch
            {
                LegacyDotNetAnalyzer => new LegacyDotNetAnalyzer(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero))),
                GitleaksSecretScanner => new GitleaksSecretScanner(useGitleaksCli: false),
                _ => a,
            })
            .ToList();

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal); // .git nesneleri salt-okunur
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Geçici klasör temizliği en iyi çabadır.
        }
    }
}

/// <summary>
/// QODR-0176 — v6.1 "Golden Repo" ölçümü, totolojik değil: etiketli bağımsız doğruluk kümesine karşı GERÇEK precision/recall, eşik altında CI kırılır,
/// sonuçlar rapora yazılır, tarama süresi bütçelidir.
/// </summary>
public class CorpusPrecisionRecallTests(CorpusRun run, ITestOutputHelper output) : IClassFixture<CorpusRun>
{
    [Fact]
    public void Corpus_ArchiveIsUnchanged_ComparedToItsRecordedHash()
    {
        var corpusDir = Path.Combine(AppContext.BaseDirectory, "Corpus");
        var actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(corpusDir, "for-qodrion.zip")))).ToLowerInvariant();
        var recorded = File.ReadAllText(Path.Combine(corpusDir, "for-qodrion.zip.sha256")).Trim().ToLowerInvariant();

        Assert.True(actual == recorded,
            "Korpus zip'i değişti ama kayıtlı SHA256 güncellenmedi: etiketleri (labels.json) yeniden gözden geçirin, sonra for-qodrion.zip.sha256'yı güncelleyin.");
    }

    [Fact]
    public void Corpus_EveryProjectHasLabels_AndEveryLabelHasAProject()
    {
        var projectDirs = Directory.GetDirectories(run.Root).Select(Path.GetFileName).Order().ToList();

        Assert.Equal(projectDirs, run.Labels.Projects.Keys.Order().ToList());
        Assert.All(run.Labels.Projects.Values.SelectMany(p => p.TruePositives), t =>
        {
            Assert.StartsWith("QD-", t.Rule);
            Assert.True(t.Count > 0);
        });
        Assert.All(run.Labels.Projects.Values.SelectMany(p => p.Missed), m => Assert.True(m.Count > 0 && !string.IsNullOrWhiteSpace(m.Description)));
    }

    [Fact]
    public void Corpus_LabelsReferenceExistingFiles()
    {
        foreach (var (project, label) in run.Labels.Projects)
        {
            var files = label.TruePositives.Select(t => t.File).Concat(label.Missed.Where(m => m.File is not null && m.Rule is not null).Select(m => m.File!));
            foreach (var file in files.Where(f => f != "." && f != CorpusRun.AnyProjectInCycle))
            {
                Assert.True(File.Exists(Path.Combine(run.Root, project, file)) || Directory.Exists(Path.Combine(run.Root, project, file)),
                    $"{project}: etiketteki dosya yok: {file}");
            }
        }
    }

    [Fact]
    public void Scans_FinishWithoutAnalyzerFailures()
    {
        Assert.True(run.Problems.Count == 0, string.Join(Environment.NewLine, run.Problems));
    }

    [Fact]
    public void Precision_Recall_AndPerformance_MeetTheThresholds_AndTheReportIsWritten()
    {
        var result = CorpusMetrics.Compute(run.Labels, run.Predictions, run.ElapsedMs);
        var violations = CorpusMetrics.CheckThresholds(result, run.Thresholds);
        var report = CorpusMetrics.Report(result, run.Thresholds, violations);

        // CI bu dosyayı artifact + step summary olarak yayınlar.
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "corpus-report.md"), report);
        output.WriteLine(report);

        Assert.True(violations.Count == 0, "Korpus eşikleri aşıldı:" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ImpossibleThresholds_AgainstTheRealCorpus_ProduceViolations_ProvingTheGateIsWired()
    {
        var result = CorpusMetrics.Compute(run.Labels, run.Predictions, run.ElapsedMs);
        var impossible = new Thresholds(1.0, 1.0, 1.0, 1.0, 1.0, 1, 1);

        var violations = CorpusMetrics.CheckThresholds(result, impossible);

        Assert.Contains(violations, v => v.StartsWith("Precision"));
        Assert.Contains(violations, v => v.StartsWith("Recall (tümü)"));
        Assert.Contains(violations, v => v.StartsWith("Toplam tarama süresi"));
        Assert.Contains(violations, v => v.StartsWith("P17_FalsePositiveTraps")); // bilinen FP'li proje kendi precision'ında değil ama süre bütçesinde de listelenir
    }

    [Fact]
    public void Scans_AreDeterministic_AcrossRepeatedRuns()
    {
        foreach (var name in new[] { "P02_HardcodedSecrets", "P16_KitchenSinkMonolith", "P19_ObfuscatedSecrets" })
        {
            var again = ScanOrchestrator.RunAsync(Path.Combine(run.Root, name), null, CorpusRun.Analyzers(), executor: new InProcessAnalyzerExecutor()).GetAwaiter().GetResult();
            var second = again.Findings
                .Select(f => $"{f.RuleId}|{CorpusRun.Anchor(Path.Combine(run.Root, name), f)}|{f.Severity}")
                .Order(StringComparer.Ordinal).ToList();
            var first = run.Predictions[name].Select(p => $"{p.Rule}|{p.File}|{p.Severity}").Order(StringComparer.Ordinal).ToList();

            Assert.Equal(first, second);
        }
    }
}

/// <summary>Ölçüm matematiğinin saf birim testleri (sentetik etiket/tahmin) — eşik testinin kendisinin doğruluğu.</summary>
public class CorpusMetricsTests
{
    private static LabelSet Labels(params (string Name, ProjectLabels Label)[] projects) =>
        new(1, "2026-12-04", "test", projects.ToDictionary(p => p.Name, p => p.Label));

    private static ProjectLabels Label(
        TruePositiveLabel[]? tp = null, MissedLabel[]? missed = null, KnownFalsePositiveLabel[]? fp = null) =>
        new(tp ?? [], fp ?? [], missed ?? []);

    private static Dictionary<string, IReadOnlyList<Prediction>> Pred(string project, params Prediction[] predictions) =>
        new() { [project] = predictions };

    [Fact]
    public void Exact_Match_GivesPerfectScores()
    {
        var labels = Labels(("A", Label(tp: [new("R1", "a.cs", 2, "High")])));

        var r = CorpusMetrics.Compute(labels, Pred("A", new("R1", "a.cs", "High"), new("R1", "a.cs", "High")));

        Assert.Equal((2, 0, 0), (r.Tp, r.Fp, r.FnMapped));
        Assert.Equal(1.0, r.Precision);
        Assert.Equal(1.0, r.RecallAll);
    }

    [Fact]
    public void ExtraFindings_AreFalsePositives_AndMissingOnesAreFalseNegatives_AsAMultiset()
    {
        var labels = Labels(("A", Label(tp: [new("R1", "a.cs", 3, "High")])));

        var extra = CorpusMetrics.Compute(labels, Pred("A", new("R1", "a.cs", "High"), new("R1", "a.cs", "High"), new("R1", "a.cs", "High"), new("R1", "a.cs", "High"), new("R2", "b.cs", "Low")));
        Assert.Equal((3, 2, 0), (extra.Tp, extra.Fp, extra.FnMapped));   // 4. R1 ve R2 fazla
        Assert.Equal(3.0 / 5.0, extra.Precision, 9);

        var fewer = CorpusMetrics.Compute(labels, Pred("A", new Prediction("R1", "a.cs", "High")));
        Assert.Equal((1, 0, 2), (fewer.Tp, fewer.Fp, fewer.FnMapped));
        Assert.Equal(1.0 / 3.0, fewer.RecallMappable, 9);
    }

    [Fact]
    public void MissedLabels_CountAgainstRecall_UnmappedOnesOnlyAgainstTotalRecall_NetworkOnesNever()
    {
        var labels = Labels(("A", Label(
            tp: [new("R1", "a.cs", 2, "High")],
            missed:
            [
                new("R2", "b.cs", 1, "Security", "eşlenebilir kaçırılan", false),
                new(null, null, 3, "Security", "kuralı olmayan", false),
                new("R3", null, 4, "Dependency", "yalnız ağda", true),
            ])));

        var r = CorpusMetrics.Compute(labels, Pred("A", new("R1", "a.cs", "High"), new("R1", "a.cs", "High")));

        Assert.Equal((2, 0, 1, 3, 4), (r.Tp, r.Fp, r.FnMapped, r.FnUnmapped, r.FnNetwork));
        Assert.Equal(2.0 / 3.0, r.RecallMappable, 9);          // 2 / (2+1)
        Assert.Equal(2.0 / 6.0, r.RecallAll, 9);               // 2 / (2+1+3)
    }

    [Fact]
    public void AMissedLabel_BecomesATruePositive_WhenTheAnalyzerStartsFindingIt()
    {
        var labels = Labels(("A", Label(missed: [new("R2", "b.cs", 1, "Security", "kaçırılan", false)])));

        var r = CorpusMetrics.Compute(labels, Pred("A", new Prediction("R2", "b.cs", "Critical")));

        Assert.Equal((1, 0, 0), (r.Tp, r.Fp, r.FnMapped));
    }

    [Fact]
    public void CriticalHighPrecision_OnlyLooksAtCriticalAndHighPredictions()
    {
        var labels = Labels(("A", Label(tp: [new("R1", "a.cs", 1, "Critical"), new("R9", "z.cs", 1, "Low")])));

        var r = CorpusMetrics.Compute(labels, Pred("A",
            new("R1", "a.cs", "Critical"),    // TP, kritik
            new("R2", "x.cs", "High"),        // FP, yüksek
            new("R3", "y.cs", "Critical"),    // FP, kritik
            new("R9", "z.cs", "Low")));       // TP ama düşük → CH hesabına girmez

        Assert.Equal((1, 2), (r.CriticalHighTp, r.CriticalHighFp));
        Assert.Equal(1.0 / 3.0, r.CriticalHighPrecision, 9);
        Assert.Equal(2.0 / 4.0, r.Precision, 9);
    }

    [Fact]
    public void PerRuleStats_AndPerProjectScores_AreReported()
    {
        var labels = Labels(
            ("A", Label(tp: [new("R1", "a.cs", 1, "High")], missed: [new("R2", "b.cs", 1, "Security", "x", false)])),
            ("B", Label()));

        var r = CorpusMetrics.Compute(labels, new Dictionary<string, IReadOnlyList<Prediction>>
        {
            ["A"] = [new("R1", "a.cs", "High")],
            ["B"] = [new("R3", "c.cs", "Medium")],
        });

        Assert.Equal(new RuleStats("R1", 1, 0, 0), r.Rules.Single(x => x.Rule == "R1"));
        Assert.Equal(new RuleStats("R2", 0, 0, 1), r.Rules.Single(x => x.Rule == "R2"));
        Assert.Equal(new RuleStats("R3", 0, 1, 0), r.Rules.Single(x => x.Rule == "R3"));
        Assert.Equal(1.0, r.Projects.Single(p => p.Project == "A").Precision);
        Assert.Equal(0.5, r.Projects.Single(p => p.Project == "A").RecallMappable);
        Assert.Equal(0.0, r.Projects.Single(p => p.Project == "B").Precision);
    }

    [Fact]
    public void EmptyProjects_AreNotPenalised()
    {
        var r = CorpusMetrics.Compute(Labels(("Clean", Label())), Pred("Clean"));

        Assert.Equal(1.0, r.Precision);
        Assert.Equal(1.0, r.RecallAll);
    }

    private static readonly Thresholds Strict = new(0.9, 0.9, 0.8, 0.5, 0.0, 1000, 500);

    [Fact]
    public void Thresholds_BreakTheBuild_WhenPrecisionOrRecallFallBelow()
    {
        var labels = Labels(("A", Label(tp: [new("R1", "a.cs", 10, "High")])));

        var precisionDrop = CorpusMetrics.Compute(labels, Pred("A",
            Enumerable.Repeat(new Prediction("R1", "a.cs", "High"), 10).Concat([new Prediction("R7", "q.cs", "High"), new Prediction("R7", "q.cs", "High")]).ToArray()));
        Assert.Contains(CorpusMetrics.CheckThresholds(precisionDrop, Strict), v => v.StartsWith("Precision"));
        Assert.Contains(CorpusMetrics.CheckThresholds(precisionDrop, Strict), v => v.StartsWith("Critical/High precision"));

        var recallDrop = CorpusMetrics.Compute(labels, Pred("A", Enumerable.Repeat(new Prediction("R1", "a.cs", "High"), 5).ToArray()));
        Assert.Contains(CorpusMetrics.CheckThresholds(recallDrop, Strict), v => v.StartsWith("Recall (eşlenebilir)"));

        var fine = CorpusMetrics.Compute(labels, Pred("A", Enumerable.Repeat(new Prediction("R1", "a.cs", "High"), 10).ToArray()));
        Assert.Empty(CorpusMetrics.CheckThresholds(fine, Strict));
    }

    [Fact]
    public void PerformanceBudgets_AreEnforced_TotalAndPerProject()
    {
        var labels = Labels(("A", Label()), ("B", Label()));

        var slow = CorpusMetrics.Compute(labels, new Dictionary<string, IReadOnlyList<Prediction>>(), new Dictionary<string, long> { ["A"] = 700, ["B"] = 400 });
        var violations = CorpusMetrics.CheckThresholds(slow, Strict);

        Assert.Contains(violations, v => v.StartsWith("Toplam tarama süresi 1100"));
        Assert.Contains(violations, v => v.StartsWith("A: 700 ms"));
        Assert.DoesNotContain(violations, v => v.StartsWith("B:"));
    }

    [Fact]
    public void PerProjectRecallFloor_CatchesASingleRegressedProject()
    {
        var labels = Labels(("Good", Label(tp: [new("R1", "a.cs", 1, "High")])), ("Bad", Label(tp: [new("R1", "a.cs", 1, "High")])));
        var r = CorpusMetrics.Compute(labels, new Dictionary<string, IReadOnlyList<Prediction>> { ["Good"] = [new("R1", "a.cs", "High")], ["Bad"] = [] });

        var violations = CorpusMetrics.CheckThresholds(r, Strict with { MinPerProjectMappableRecall = 0.5, MinRecallMappable = 0.0, MinRecallAll = 0.0 });

        Assert.Single(violations, v => v.StartsWith("Bad:"));
    }

    [Fact]
    public void Report_ContainsStatus_Tables_AndViolations()
    {
        var labels = Labels(("A", Label(tp: [new("R1", "a.cs", 1, "High")])));
        var r = CorpusMetrics.Compute(labels, Pred("A"));
        var violations = CorpusMetrics.CheckThresholds(r, Strict);

        var report = CorpusMetrics.Report(r, Strict, violations);

        Assert.Contains("**Durum:** KALDI", report);
        Assert.Contains("## İhlaller", report);
        Assert.Contains("| A | 0 | 0 | 1 | 0 |", report);
        Assert.Contains("| R1 | 0 | 0 | 1 |", report);
        Assert.Contains("**Durum:** GEÇTİ", CorpusMetrics.Report(CorpusMetrics.Compute(Labels(("A", Label())), Pred("A")), Strict, []));
    }
}
