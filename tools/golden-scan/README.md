# golden-scan — analizör regresyon (golden) aracı

`Qodrion.Worker` analizörlerini (Analyzers/Common/Fingerprint/Orchestration **kaynak olarak**) bir konsol aracına derler ve bir **fixture kökündeki her alt klasörü ayrı bir proje** gibi tarar. Sonucu (RuleId, severity, göreli dosya, SEC-001 için satır) normalize eder ve `expected.json` ile karşılaştırır. Amaç: kural değişikliklerinin hangi projelerde hangi bulguları eklediğini/kaybettirdiğini otomatik görmek; elle yazılan beklenti dokümanının bayatlamasını önlemek.

Fixture seti (29 proje, 162 bulgu): `D:\OCA-TAXTEN\GIT-PROJECTS\DOTNET\TEST_PROJECTS\FOR_QODRION` — insan okunur beklenti ve yorumlar oradaki `BEKLENEN_SONUCLAR.md`'de.

## Kullanım
```bash
# Karşılaştır (varsayılan). Fark varsa çıkış kodu 1, farklar stderr'e yazılır.
dotnet run --project tools/golden-scan -- <fixtureKökü>

# Kural değişikliği bilinçliyse golden'ı yenile (git diff ile gözden geçirin!)
dotnet run --project tools/golden-scan -- <fixtureKökü> --update

# Tek proje / önek: yalnız P1* projeleri karşılaştır veya güncelle
dotnet run --project tools/golden-scan -- <fixtureKökü> --only P1

# Normalize çıktıyı yazdır
dotnet run --project tools/golden-scan -- <fixtureKökü> --print
```
Seçenekler: `--golden <dosya>` (varsayılan `tools/golden-scan/expected.json`), `--today yyyy-MM-dd` (EOL sınıflandırması için sabit saat; varsayılan **2026-12-04**).

## Tasarım notları
- **Deterministik saat:** `LegacyDotNetAnalyzer` tarihe duyarlıdır (`DotNetLifecycleRegistry`). Araç sabit bir `TimeProvider` verir; yoksa golden her takvim eşiğinde kırılırdı. Referans tarihi golden içinde saklanır; farklı `--today` uyarı verir.
- **Analizör listesi:** `ScanOrchestrator.DefaultAnalyzers` ile aynı küme/sıra (tek fark sabit saat). Orada analizör eklenir/çıkarılırsa `GoldenScan.BuildAnalyzers` güncellenmeli.
- **Normalizasyon:** mutlak yol → göreli; `FindingId`/süre yok; `QD-DOTNET-ARCH-005` dosyası dosya sıralamasına bağlı olduğu için `<any-project-in-cycle>` yazılır; satır yalnız `QD-DOTNET-SEC-001` için karşılaştırılır. Karşılaştırma çoklu küme (aynı satırdan N tane) bazlıdır.
- **Kapsam dışı:** OSV canlı sorgusu kapalı (ağ gerektirir, kararsız), differential scan (`ChangedFiles`) yok, Windows Agent/Worker mesajlaşma yok — yalnız statik analizörler.
- Slnx'e eklenmedi; bağımsız araçtır (CI'a eklemek için fixture'ların repo içine alınması gerekir).

## Derleme
Hedef `net10.0` (Worker ile aynı). Ana makinede yalnız .NET SDK 8/9 varsa:
```bash
dotnet run --project tools/golden-scan -p:GOLDEN_TFM=net9.0 -- <fixtureKökü>
```
veya devir notundaki gibi Docker (`mcr.microsoft.com/dotnet/sdk:10.0`) ile çalıştırın.

## Bilinen beklenti kaymaları
`expected.json`, **mevcut** kuralların çıktısıdır (kural boşlukları dahil — ör. klasik `.csproj` xmlns hatası, P10/P16'da EOL-001 yok). Bu hatalar düzeltildiğinde `--check` fark verir; sonuç doğruysa `--update` ile golden güncellenir ve `BEKLENEN_SONUCLAR.md` §5 gözden geçirilir.
