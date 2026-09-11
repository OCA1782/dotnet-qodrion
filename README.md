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

Bu repo şu an iskelet aşamasındadır; uygulama kodu henüz yazılmamıştır.
Sonraki adım, dokümantasyondaki v6.1 sprint planına göre Sprint 0
(proje altyapısı: solution yapısı, Docker Compose, PostgreSQL, RabbitMQ,
CI) kapsamının hazırlanmasıdır.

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
