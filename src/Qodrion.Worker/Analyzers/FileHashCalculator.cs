using System.Security.Cryptography;
using Qodrion.Worker.Common;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QODR-0117 — Diferansiyel/incremental scan modu: proje kökündeki
/// dosyaların içerik hash'lerini hesaplar (bir sonraki taramanın
/// "hangi dosyalar değişti" karşılaştırması için) ve iki hash haritası
/// arasındaki değişen dosyaları çıkarır. `ProjectFingerprintScanner`'ın
/// tech-stack fingerprint'iyle karıştırılmamalı — bu, dosya İÇERİĞİNİN
/// hash'idir.
/// </summary>
public static class FileHashCalculator
{
    public static Dictionary<string, string> Compute(string rootPath, IEnumerable<string>? ignoreRules)
    {
        var ignored = FileSystemWalker.BuildIgnoreSet(ignoreRules);
        var hashes = new Dictionary<string, string>();

        foreach (var file in FileSystemWalker.EnumerateFiles(rootPath, ignored))
        {
            try
            {
                hashes[file] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            }
            catch (IOException)
            {
                // Okunamayan (kilitli/geçici) bir dosya hash haritasına hiç
                // eklenmez — bu, mevcut analyzer'ların IOException'da
                // sessizce atladığı davranışla tutarlıdır; böyle bir dosya
                // ne "değişti" ne "aynı" sayılır, o tur için yok sayılır.
            }
        }

        return hashes;
    }

    /// <summary>
    /// `current`'taki, `previous`'ta karşılığı olmayan (yeni) veya hash'i
    /// farklı olan dosyaları döner. `previous`'ta olup `current`'ta
    /// olmayan (silinmiş) dosyalar zaten `current`'ı gezmediğimiz için
    /// hiç görünmez.
    /// </summary>
    public static HashSet<string> DiffChanged(
        IReadOnlyDictionary<string, string> current, IReadOnlyDictionary<string, string> previous)
    {
        var changed = new HashSet<string>();
        foreach (var (file, hash) in current)
        {
            if (!previous.TryGetValue(file, out var previousHash) || previousHash != hash)
            {
                changed.Add(file);
            }
        }

        return changed;
    }
}
