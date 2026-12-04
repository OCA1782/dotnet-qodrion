using System.Text.RegularExpressions;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0167 — TEST HİJYENİ: flake'lerin kök neden sınıfı "testlerin paylaştığı süreç-genel durumu" değiştirmesiydi
/// (ortam değişkenleri, paylaşılan temp klasörünü sayma). Bu koruma, yenisinin sessizce eklenmesini engeller.
/// </summary>
public class TestHygieneTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Qodrion.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repo kökü bulunamadı.");
    }

    private static IEnumerable<string> TestSources() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    /// <summary>Süreç-genel ortam değişkenini değiştiren dosyalar: ya paralel dışı bir koleksiyonda olmalı ya da modül başlatıcı olmalı.</summary>
    [Fact]
    public void ProcessWideEnvironmentChanges_AreOnlyAllowedInSerializedCollections()
    {
        var offenders = new List<string>();
        foreach (var file in TestSources())
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("Environment.SetEnvironmentVariable(") || file.EndsWith("TestHygieneTests.cs"))
            {
                continue;
            }

            var isModuleInitializer = text.Contains("[ModuleInitializer]"); // QueueIsolation: süreç başında, testlerden önce
            var isSerialized = text.Contains("DisableParallelization = true");
            if (!isModuleInitializer && !isSerialized)
            {
                offenders.Add(Path.GetRelativePath(RepoRoot(), file));
            }
        }

        Assert.True(offenders.Count == 0,
            "Süreç-genel ortam değişkenini DEĞİŞTİREN ama paralel çalışmayı kapatmayan test dosyaları (paralel testleri rastgele bozar): "
            + string.Join(", ", offenders)
            + ". Çözüm: [CollectionDefinition(..., DisableParallelization = true)] kullanın.");
    }

    /// <summary>Sistem temp'ini toptan sayan/silen kalıplar paralel testlerle yarışır; yalıtılmış temp kökü kullanın.</summary>
    [Fact]
    public void Tests_DoNotCountOrSweepTheSharedSystemTempDirectory()
    {
        var pattern = new Regex(@"(GetDirectories|GetFiles|EnumerateDirectories|EnumerateFiles)\(\s*Path\.GetTempPath\(\)", RegexOptions.Compiled);
        var offenders = TestSources()
            .Where(f => !f.EndsWith("TestHygieneTests.cs") && pattern.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoRoot(), f))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Paylaşılan sistem temp klasörünü toptan listeleyen testler (paralel testlerle yarışır): " + string.Join(", ", offenders)
            + ". Çözüm: teste özel bir temp kökü (Directory.CreateTempSubdirectory) kullanın ve onu sayın.");
    }
}
