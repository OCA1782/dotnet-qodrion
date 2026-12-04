namespace Qodrion.Worker.Analyzers;

public enum LifecycleState
{
    /// <summary>Destek sürüyor ve bitişe 12 aydan fazla var (ya da sürüm bilinmiyor).</summary>
    Supported,

    /// <summary>Destek bitişine 12 aydan az kaldı (QD-LEGACY-EOL-002).</summary>
    NearEndOfSupport,

    /// <summary>Destek bitti (QD-LEGACY-EOL-001).</summary>
    EndOfSupport,
}

/// <summary>
/// QODR-0166 — TARİH DUYARLI .NET yaşam döngüsü kayıt defteri. Eskiden "EOL" ve "yakında EOL" sürüm kümeleri sabit
/// koddu: .NET 8/9'un desteği 10 Kasım 2026'da bittiği halde analyzer "12 ay içinde bitecek" demeye devam ediyordu
/// (v6.1 Ek B "güncellenebilir lifecycle registry" şartı). Artık her ana sürüm için Microsoft'un destek BİTİŞ tarihi
/// tutulur ve sınıflandırma ŞİMDİKİ tarihe göre hesaplanır (saat <see cref="TimeProvider"/> ile enjekte edilir).
/// Yeni bir .NET sürümü çıkınca yalnızca bu tabloya satır eklenir.
/// Kaynak: https://dotnet.microsoft.com/platform/support/policy/dotnet-core
/// </summary>
public static class DotNetLifecycleRegistry
{
    /// <summary>Ana sürüm → desteğin bittiği tarih (.NET Core 2.1/3.1 ve .NET 5+ için).</summary>
    public static readonly IReadOnlyDictionary<int, DateOnly> EndOfSupportDates = new Dictionary<int, DateOnly>
    {
        [2] = new(2021, 8, 21),   // .NET Core 2.1
        [3] = new(2022, 12, 13),  // .NET Core 3.1
        [5] = new(2022, 5, 10),
        [6] = new(2024, 11, 12),
        [7] = new(2024, 5, 14),
        [8] = new(2026, 11, 10),
        [9] = new(2026, 11, 10),  // STS, 24 aya uzatıldı
        [10] = new(2028, 11, 14), // LTS
    };

    /// <summary>"Yakında" penceresi (ay): v6.1 "12 ay içinde destek dışı".</summary>
    public const int NearEndWindowMonths = 12;

    public static LifecycleState Classify(int majorVersion, DateOnly today)
    {
        if (!EndOfSupportDates.TryGetValue(majorVersion, out var endOfSupport))
        {
            return LifecycleState.Supported; // bilinmeyen (ör. henüz tabloya girmemiş yeni) sürüm için sahte alarm üretme
        }

        if (today >= endOfSupport)
        {
            return LifecycleState.EndOfSupport;
        }

        return today >= endOfSupport.AddMonths(-NearEndWindowMonths) ? LifecycleState.NearEndOfSupport : LifecycleState.Supported;
    }
}
