namespace Qodrion.Api.Remediation;

public record RollbackGuidanceResponse(Guid PatchRunId, bool AutoRevert, IReadOnlyList<string> Steps);

/// <summary>
/// QODR-0172 — v6.1 §12: Qodrion hiçbir değişikliği kendisi uygulamaz ve OTOMATİK geri almaz; bu rehber kullanıcının
/// manuel dönüş adımlarını açıklar. İçerik sabittir (kullanıcı verisi/yol içermez).
/// </summary>
public static class RollbackGuidance
{
    public static RollbackGuidanceResponse For(Guid patchRunId) => new(patchRunId, AutoRevert: false,
    [
        "Qodrion bu diff'i çalışma kopyanıza uygulamadı ve uygulamaz; otomatik geri alma (auto-revert) yoktur.",
        "Diff'i henüz uygulamadıysanız geri almanız gereken bir şey yoktur.",
        "Diff'i uyguladıysanız, uyguladığınız çalışma kopyasında: git apply -R <diff-dosyası>",
        "Değişiklikler için yerel bir branch oluşturduysanız: git switch <ana-branch> && git branch -D <branch-adı>",
        "Commit ettiyseniz: git revert <commit>. Ana branch'e hiçbir zaman otomatik yazılmaz.",
    ]);
}
