namespace Qodrion.Worker.BuildTest;

/// <summary>
/// QODR-0173 — Build/Test motorunun yapılandırması. GÜVENLİK: build/test, taranan (güvenilmeyen olabilecek) kodu ÇALIŞTIRIR
/// (MSBuild hedefleri, analyzer'lar, testler). Bu yüzden operatör opt-in'i zorunludur: <see cref="Enabled"/> varsayılan KAPALIDIR
/// ve scan isteğindeki <c>buildTestEnabled</c> tek başına yetmez.
/// </summary>
public class BuildTestOptions
{
    public const string SectionName = "BuildTest";

    /// <summary>Operatör anahtarı; false iken istenen build/test "NotRun" (gerekçeyle) döner.</summary>
    public bool Enabled { get; set; }

    public string DotnetPath { get; set; } = "dotnet";

    public int BuildTimeoutSeconds { get; set; } = 300;
    public int TestTimeoutSeconds { get; set; } = 600;

    /// <summary>Hata çıktısının mesaja/DB'ye taşınan kuyruk uzunluğu (karakter).</summary>
    public int MaxOutputChars { get; set; } = 4000;

    /// <summary>Hedef olarak bir çözüm dosyası yoksa tek tek build edilecek en fazla .csproj sayısı.</summary>
    public int MaxProjects { get; set; } = 20;
}

public static class BuildTestOutcomes
{
    /// <summary>Çalıştırılmadı (kapalı/SDK yok/hedef yok); <see cref="BuildTestResult.Reason"/> nedenini söyler.</summary>
    public const string NotRun = "NotRun";
    public const string Passed = "Passed";
    public const string BuildFailed = "BuildFailed";
    public const string TestsFailed = "TestsFailed";
    public const string TimedOut = "TimedOut";
}

public record TestRunSummary(int Total, int Passed, int Failed, int Skipped);

/// <param name="LineCoveragePercent">Cobertura raporlarından birleşik satır kapsamı (0-100); rapor üretilmediyse null.</param>
/// <param name="OutputTail">Yalnızca başarısızlıkta: çıktının son kısmı (yol/sır temizlenmiş, uzunluğu sınırlı).</param>
public record BuildTestResult(
    string Outcome,
    int BuildErrors = 0,
    int BuildWarnings = 0,
    TestRunSummary? Tests = null,
    double? LineCoveragePercent = null,
    string? Reason = null,
    string? OutputTail = null)
{
    public static BuildTestResult NotRun(string reason) => new(BuildTestOutcomes.NotRun, Reason: reason);
}

/// <summary>Bir projenin (modülün) bağımlılık grafındaki etkisi: <see cref="Dependents"/> = onu doğrudan/dolaylı kullanan (test olmayan) proje sayısı.</summary>
/// <param name="ProjectDir">Proje klasörünün mutlak yolu — bulguların <c>FilePath</c>'i ile aynı biçimde (önek eşleşmesi için).</param>
public record ProjectImpact(string ProjectDir, string ProjectName, int Dependents, int TotalProjects);
