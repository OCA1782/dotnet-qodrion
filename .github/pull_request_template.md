## Özet
<!-- Ne değişti ve neden? İlgili görev: QODR-XXXX -->

## Kontrol listesi (işaretlenmeyen madde için nedenini yazın)

**Genel**
- [ ] Testler eklendi/güncellendi; yeni/değişen satırlar kapsanıyor (PR kapısı: değişen satırlar ≥ %90)
- [ ] Zamana bağlı kod `TimeProvider` kullanıyor (testlerde `FakeTimeProvider`); `DateTime.UtcNow` eklenmedi
- [ ] Hata yutan boş `catch` yok (gerekçe yorumu şart; `NoSilentCatchBlocks` testi)

**Yeni/değişen API endpoint'i**
- [ ] `RequireAuthorization(...)` ve doğru politika (`EveryApiEndpoint_RequiresAuthorization…` testi)
- [ ] Tenant kontrolü (EF global filtre var; endpoint'te açık karşılaştırma da korunuyor)
- [ ] Girdi DTO'sunda uzunluk sınırları (`[property: StringLength]`)
- [ ] Yanıt tipi `.Produces<T>()` ile belgelendi; OpenAPI anlık görüntüsü güncellendi
      (`QODRION_UPDATE_OPENAPI=1 dotnet test --filter OpenApiDocument`, ardından `cd web && npm run gen:api`)

**Yeni/değişen RabbitMQ mesajı**
- [ ] API tarafı yayın **outbox** üzerinden (doğrudan broker çağrısı yok)
- [ ] Tüketici **idempotent** (aynı mesajın iki kez gelmesi durumu bozmaz) ve hata yolu `DeadLetter.HandleFailureAsync`
- [ ] Korelasyon kimliği taşınıyor

**Veri modeli**
- [ ] EF migration eklendi (`HasPendingModelChanges` testi); gerçek PostgreSQL testi gerekiyorsa eklendi
- [ ] Gizli veri (token/anahtar) DB'ye düz metin yazılmıyor (DataProtection)

**Yapılandırma / operasyon**
- [ ] Yeni ayar `StartupConfigValidator`'da doğrulanıyor; compose/CI/runbook güncellendi
- [ ] Web: sözleşme tipi `lib/generated/openapi.d.ts` ile uyumlu (`npm run typecheck`)

**v6.1 spec uyumu**
- [ ] Bu değişiklik v6.1'den **yeni bir sapma** eklemiyor; ekliyorsa `architecture/qodr-0166-v61-izlenebilirlik-matrisi.md` ve ilgili görev güncellendi
- [ ] Bir sapmayı kapatıyorsa matristeki satır güncellendi

**Süreç**
- [ ] `DEVIR-NOTU.md` güncellendi (yeni konu/komut/uyarı varsa) — docs reposunda
