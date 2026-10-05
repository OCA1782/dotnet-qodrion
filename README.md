# Qodrion

Software governance for AI-era engineering.

AI destekli yazılım kalite, güvenlik, modernizasyon ve yönetişim
platformu. Local-first analiz, deterministic risk scoring ve
kullanıcı onaylı (controlled) remediation ilkeleriyle çalışır.

Bu repo Qodrion'un **kaynak kodunu** içerir. Ürün gereksinimleri, teknik
tasarım, API/DB kararları, sprint planı ve iş akışı dokümanları ayrı bir
repoda tutulur:

- Dokümantasyon: https://github.com/OCA1782/dotnet-qodrion-docs

## Durum

**MVP (Sprint 0-8) + post-MVP sertleştirme turları tamamlandı** (bkz.
`QODR-0001`-`QODR-0135` görev/session kayıtları, dokümantasyon
reposunda). Platform şu an itibarıyla şunları içerir: 10 analyzer / 35
policy kuralı, incremental (diferansiyel) scan, N-of-M çok onaylı
governance, AI destekli reasoning (redaction + prompt template +
response validation), remediation plan/patch-run/dry-run akışı, 3
formatlı rapor üretimi (Markdown/DOCX/PDF), retention job'ları,
Break-Glass gate override, login rate limiting ve güvenlik header'ları.
Güncel çıkış kriteri değerlendirmesi için `docs/qodrion/architecture/
qodr-0059-mvp-cikis-kriterleri-kontrol-listesi.md`.

## Klasör yapısı

```
.
├── Qodrion.slnx
├── src/
│   ├── Qodrion.Api/       (ASP.NET Core Minimal API, .NET 10 LTS)
│   └── Qodrion.Worker/    (.NET Worker Service — analyzer orchestration, DB-free)
├── web/                   (Next.js 16 + TypeScript, App Router)
├── tests/                 (xUnit — Api/Worker/WindowsAgent)
├── infra/certs/           (opsiyonel kurumsal TLS root sertifikası, bkz. README)
├── docker-compose.yml     (postgres, rabbitmq, api, worker, web)
├── .env.example
└── .github/workflows/ci.yml
```

## Yerel geliştirme

### .NET tarafı
```
dotnet build
dotnet test
dotnet run --project src/Qodrion.Api   # GET /health -> 200
```

### Web (Next.js) — container içinde (host'ta Node.js yok)
```
podman compose build web
podman compose up web
```
Lockfile (`web/package-lock.json`) commit edilmiştir; bağımlılık
değişikliği sonrası `npm ci` container içinde çalıştırılır (Dockerfile).

### Tüm stack (Podman/Docker)
```
cp .env.example .env
podman compose up --build
```

> Bu ortamda host üzerinde Node.js yoktur; tüm npm işlemleri (`npm
> install`/`ci`/`audit`, build) `podman exec`/`podman compose build`
> üzerinden container içinde yapılır. Tüm stack (postgres, rabbitmq,
> api, worker, web) bu oturumda uçtan uca canlı olarak doğrulanmıştır.

## Hedef teknik mimari (özet)

| Bileşen | Teknoloji |
|---|---|
| Web Console | Next.js + React + TypeScript |
| Backend API | ASP.NET Core / .NET 10 LTS |
| Worker | .NET Worker (analyzer orchestration) |
| Database | PostgreSQL |
| Queue | RabbitMQ |
| Legacy .NET analiz | Windows Agent (müşteri ortamında local) |

Detaylar için dokümantasyon reposundaki v6.1 dokümanına bakınız.
