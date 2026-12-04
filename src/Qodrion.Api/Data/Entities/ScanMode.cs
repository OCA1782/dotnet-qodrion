namespace Qodrion.Api.Data.Entities;

/// <summary>
/// QODR-0167 — v6.1 §6 "Scan türü": taramanın kapsamı.
/// <list type="bullet">
/// <item><c>Full</c> — seçilen klasör/Git working copy'nin tamamı (varsayılan).</item>
/// <item><c>Incremental</c> — SHA256 dosya-hash indeksi ile değişmeyen dosyalar ağır analizden atlanır.</item>
/// <item><c>Differential</c> — "Differential Scan Lite": Git working copy ↔ HEAD farkı (değişen + izlenmeyen dosyalar).
/// İki keyfi commit arası fark Faz 2, uzak PR analizi Faz 3 (roadmap) — bu enum'da YOK.</item>
/// </list>
/// </summary>
public enum ScanMode
{
    Full,
    Incremental,
    Differential,
}
