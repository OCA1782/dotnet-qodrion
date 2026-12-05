using Qodrion.Worker.BuildTest;
using Qodrion.Worker.Messaging;

namespace Qodrion.Worker.Remediation;

/// <summary>
/// `RemediationDryRunRequested` mesajının tüm iş mantığını (RabbitMQ'dan bağımsız) barındıran statik metot.
/// QODR-0175 — dry-run artık <b>geçici bir kopyada</b> çalışır (kaynak klasöre HİÇBİR ŞEY yazılmaz):
/// (1) yamalar aynı dosyada ofsetler kaymasın diye <i>alttan üste</i> sırayla kopyaya uygulanır; (2) her değişen dosya söz dizimi denetiminden geçer;
/// (3) özgün ↔ yamalı dosyalar arasında <b>gerçek birleşik diff</b> üretilir ve <c>git apply --check</c> ile KAYNAĞA temiz uygulandığı doğrulanır;
/// (4) yamalı kopyada <c>dotnet build/test</c> (operatör opt-in'li BuildTest motoru) — build/test başarısızsa durum <c>DryRunFailed</c>
/// (proje yamadan ÖNCE de derlenmiyorsa bu tanılamada belirtilir); (5) başarılıysa yerel dal önerisi üretilir.
/// Build çalıştırılamazsa (kapalı/SDK yok) dry-run söz dizimi doğrulamasıyla başarılı olabilir, ama <c>BuildOutcome=NotRun</c> açıkça bildirilir.
/// </summary>
public static class RemediationProcessor
{
    /// <summary>Geriye dönük uyumlu eşzamanlı sarmalayıcı: build doğrulaması YAPMAZ (yalnızca söz dizimi + diff).</summary>
    public static RemediationDryRunCompleted Process(string rootPath, RemediationDryRunRequested request) =>
        ProcessAsync(rootPath, request, new NoBuildVerifier(), CancellationToken.None).GetAwaiter().GetResult();

    public static async Task<RemediationDryRunCompleted> ProcessAsync(
        string rootPath, RemediationDryRunRequested request, IRemediationBuildVerifier verifier, CancellationToken cancellationToken)
    {
        var sandbox = RemediationSandbox.Create(rootPath);
        try
        {
            var diagnostics = new List<string>();
            var originals = new Dictionary<string, string?>(StringComparer.Ordinal); // göreli yol → özgün metin (yeni dosya: null)
            var allSucceeded = true;

            // Aynı dosyada alttan üste: üstteki satır numaraları yamalardan etkilenmez.
            var ordered = request.Findings
                .OrderBy(f => f.FilePath, StringComparer.Ordinal)
                .ThenByDescending(f => f.LineStart ?? 0)
                .ToList();

            foreach (var finding in ordered)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var templateResult = PatchTemplateRegistry.Apply(sandbox, finding);
                if (!templateResult.Success)
                {
                    allSucceeded = false;
                    diagnostics.Add($"[{finding.RuleId}] {finding.FilePath}: {templateResult.ErrorMessage}");
                    continue;
                }

                var validation = DryRunValidator.Validate(templateResult.ModifiedFilePath!, templateResult.ModifiedContent!);
                if (!validation.Success)
                {
                    allSucceeded = false;
                    diagnostics.Add($"[{finding.RuleId}] {finding.FilePath}: {validation.Diagnostics}");
                    continue;
                }

                var relative = templateResult.ModifiedFilePath!.Replace('\\', '/');
                var sandboxPath = Path.Combine(sandbox, relative);
                if (!originals.ContainsKey(relative))
                {
                    var sourcePath = Path.Combine(rootPath, relative);
                    originals[relative] = File.Exists(sourcePath) ? File.ReadAllText(sourcePath) : null;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(sandboxPath)!);
                File.WriteAllText(sandboxPath, RemediationSandbox.MatchOriginalStyle(originals[relative], templateResult.ModifiedContent!));
            }

            var diff = BuildDiff(sandbox, originals);
            string? buildOutcome = null;
            string? branchSuggestion = null;

            if (diff is not null)
            {
                // Yama KAYNAĞA temiz uygulanıyor mu? (yazmaz)
                var (applies, message) = await RemediationSandbox.CheckPatchAppliesAsync(rootPath, diff, cancellationToken);
                if (applies == false)
                {
                    allSucceeded = false;
                    diagnostics.Add($"Üretilen yama kaynağa temiz uygulanmıyor (git apply --check): {message}");
                }

                // NoBuildVerifier: bilinçli yalnızca-söz-dizimi modu (eski çağıranlar) — build alanı/uyarısı üretilmez.
                if (allSucceeded && verifier is not NoBuildVerifier)
                {
                    var build = await verifier.VerifyAsync(sandbox, cancellationToken);
                    buildOutcome = build.Outcome;
                    if (build.Outcome is BuildTestOutcomes.BuildFailed or BuildTestOutcomes.TestsFailed or BuildTestOutcomes.TimedOut)
                    {
                        allSucceeded = false;
                        diagnostics.Add($"Yamalı kopyada {Describe(build.Outcome)}: {build.Reason}{Environment.NewLine}{build.OutputTail}".TrimEnd());
                        diagnostics.Add(await BaselineNoteAsync(rootPath, verifier, cancellationToken));
                    }
                    else if (build.Outcome == BuildTestOutcomes.NotRun)
                    {
                        diagnostics.Add($"Build doğrulanamadı (yalnızca söz dizimi denetlendi): {build.Reason}");
                    }
                }
            }

            if (allSucceeded && diff is not null)
            {
                branchSuggestion = BuildBranchSuggestion(request, ordered);
            }

            var status = allSucceeded ? "DryRunSucceeded" : "DryRunFailed";
            var combinedDiagnostics = diagnostics.Count > 0 ? string.Join(Environment.NewLine, diagnostics.Where(d => d.Length > 0)) : null;
            return new RemediationDryRunCompleted(request.PatchRunId, status, diff, combinedDiagnostics, buildOutcome, branchSuggestion);
        }
        finally
        {
            RemediationSandbox.Delete(sandbox);
        }
    }

    private static string Describe(string outcome) => outcome switch
    {
        BuildTestOutcomes.BuildFailed => "derleme hatası",
        BuildTestOutcomes.TestsFailed => "test hatası",
        _ => "build/test zaman aşımı",
    };

    /// <summary>Build yamadan mı kaynaklanıyor? Özgün (yamasız) kopyada da derlenmiyorsa söyler (yalnızca arıza durumunda, ek bir build).</summary>
    private static async Task<string> BaselineNoteAsync(string rootPath, IRemediationBuildVerifier verifier, CancellationToken cancellationToken)
    {
        var baseline = RemediationSandbox.Create(rootPath);
        try
        {
            var result = await verifier.VerifyAsync(baseline, cancellationToken);
            return result.Outcome is BuildTestOutcomes.BuildFailed or BuildTestOutcomes.TestsFailed
                ? "Not: proje yama OLMADAN da derlenmiyor/testleri geçmiyor (hata yamadan bağımsız olabilir)."
                : "Not: proje yama olmadan derleniyor — hata yamanın getirdiği değişiklikten kaynaklanıyor.";
        }
        finally
        {
            RemediationSandbox.Delete(baseline);
        }
    }

    private static string? BuildDiff(string sandbox, Dictionary<string, string?> originals)
    {
        var parts = new List<string>();
        foreach (var (relative, original) in originals.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var modified = File.ReadAllText(Path.Combine(sandbox, relative));
            if (original != modified)
            {
                parts.Add(UnifiedDiff.Create(relative, original, modified));
            }
        }

        return parts.Count == 0 ? null : string.Concat(parts);
    }

    /// <summary>Kaynak klasöre YAZILMAZ: yalnızca kullanıcının kendi çalıştıracağı komutlar önerilir.</summary>
    private static string BuildBranchSuggestion(RemediationDryRunRequested request, IReadOnlyList<RemediationFindingInfo> findings)
    {
        var shortId = request.PatchRunId.ToString("N")[..8];
        var rules = string.Join(", ", findings.Select(f => f.RuleId).Distinct().Order());
        return $"""
            Önerilen yerel dal (Qodrion kaynak klasörünüze hiçbir şey yazmadı):
              git checkout -b qodrion/fix-{shortId}
              git apply qodrion-{shortId}.patch      # "Diff'i indir" ile aldığınız yama
              git add -A
              git commit -m "Qodrion: {rules} düzeltmeleri"
            Birleştirmeden önce testleri çalıştırın ve değişikliği gözden geçirin; ana dala doğrudan itmeyin.
            """;
    }
}
