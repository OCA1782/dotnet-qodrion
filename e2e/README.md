# Qodrion uçtan uca (E2E) arayüz testleri — QODR-0160

Gerçek bir tarayıcıyla (Playwright/Chromium) çalışan, ayağa kalkmış **tam Qodrion yığınına**
(web + API + worker + PostgreSQL + RabbitMQ) karşı testlerdir. Birim testlerin (Vitest/xUnit) göremediği
şeyleri yakalar: CORS, derleme anında gömülen API adresi, gerçek giriş akışı, outbox ile teslim edilen
tarama, gerçek Worker analizi.

## Çalıştırma

```bash
# 1) Yığını temiz bir veritabanıyla başlat (kurulum ekranı ilk testte çalışır!)
QODRION_SCAN_ROOT=$PWD/e2e/fixtures JWT_SECRET=$(openssl rand -hex 32) \
  docker compose up -d --build api worker web postgres rabbitmq

# 2) Testler
cd e2e && npm ci && npx playwright install chromium
E2E_WEB_URL=http://localhost:3000 E2E_API_URL=http://localhost:8080 npx playwright test
```

`E2E_PROJECT_PATH` (varsayılan `/host-projects/SampleApp`): Worker'ın gördüğü proje yolu.
`E2E_FIXTURES_DIR` (varsayılan `e2e/fixtures`): compose'un `/host-projects` olarak bağladığı **host** klasörü; `03-differential-scan.spec.ts` buraya geçici bir Git deposu (`DiffApp`) yazar ve testten sonra siler (host'ta `git` gerekir).
`fixtures/SampleApp` kasıtlı olarak sahte bir parola ve Dockerfile kusuru içerir (tarama bulgusu üretsin diye).

Testler **sıralıdır** ve aynı kurulum üzerinde ilerler; veritabanı temiz değilse ilk test (kurulum) başarısız olur.
Giriş uç noktası IP başına dakikada 5 denemeye sınırlı olduğundan test yardımcıları 429'da bekleyip yeniden dener.
