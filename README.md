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

**Sprint 0 (proje altyapısı) tamamlandı.** Bkz. `QODR-0002` görev/session
kayıtları (dokümantasyon reposunda) doğrulanan/doğrulanamayan kontroller
için.

## Klasör yapısı

```
.
├── Qodrion.slnx
├── src/
│   ├── Qodrion.Api/       (ASP.NET Core, /health endpoint, .NET 10)
│   └── Qodrion.Worker/    (.NET Worker Service iskeleti)
├── web/                   (Next.js + TypeScript, App Router)
├── docker-compose.yml     (postgres, rabbitmq, api, worker, web)
├── .env.example
└── .github/workflows/ci.yml
```

## Yerel geliştirme

### .NET tarafı (bu ortamda doğrulandı)
```
dotnet build
dotnet run --project src/Qodrion.Api   # GET /health -> 200
```

### Web (Next.js) — Node.js gerektirir
```
cd web
npm install
npm run dev
```

### Tüm stack (Docker gerektirir)
```
cp .env.example .env
docker compose up --build
```

> Not: Bu iskelet, Node.js ve Docker'ın kurulu olmadığı bir geliştirme
> ortamında hazırlanmıştır. `web/` ve `docker-compose.yml` dosyaları
> standart Next.js/Docker pratiklerine göre elle yazılmış olup bu ortamda
> çalıştırılıp doğrulanamamıştır — ilk kullanımda yukarıdaki komutlarla
> doğrulanması önerilir.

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
