using Qodrion.Worker.Messaging;

namespace Qodrion.Worker.Remediation;

/// <summary>
/// `RemediationDryRunRequested` mesajının tüm iş mantığını (RabbitMQ'dan
/// bağımsız) barındıran saf/statik metot — QODR-0050 spesifikasyonunda
/// istenen, `ScanOrchestrator`/`ScanResultConsumer.HandleMessageAsync` ile
/// aynı test edilebilirlik deseni. Her bulgu için şablon uygulanır ve
/// dry-run doğrulaması yapılır; TÜM bulgular başarılı olursa genel durum
/// `DryRunSucceeded`, aksi halde `DryRunFailed` (tüm hata mesajları
/// birleştirilerek).
/// </summary>
public static class RemediationProcessor
{
    public static RemediationDryRunCompleted Process(string rootPath, RemediationDryRunRequested request)
    {
        var diffs = new List<string>();
        var diagnostics = new List<string>();
        var allSucceeded = true;

        foreach (var finding in request.Findings)
        {
            var templateResult = PatchTemplateRegistry.Apply(rootPath, finding);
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

            diffs.Add(templateResult.DiffText!);
        }

        var status = allSucceeded ? "DryRunSucceeded" : "DryRunFailed";
        var combinedDiff = diffs.Count > 0 ? string.Join(Environment.NewLine, diffs) : null;
        var combinedDiagnostics = diagnostics.Count > 0 ? string.Join(Environment.NewLine, diagnostics) : null;

        return new RemediationDryRunCompleted(request.PatchRunId, status, combinedDiff, combinedDiagnostics);
    }
}
