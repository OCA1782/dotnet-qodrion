# Not: build context repo kokudur (bkz. docker-compose.yml), yollar buna gore.

FROM node:24-alpine AS deps
WORKDIR /app

# Opsiyonel kurumsal TLS proxy kok sertifikasi (bkz. infra/certs/README.md).
# Klasor bossa (varsayilan) bu adim no-op'tur.
COPY infra/certs/ /usr/local/share/ca-certificates/extra/
# ca-certificates paketi henuz kurulu olmadigindan (kok sertifika
# eksikligi nedeniyle) apk'nin kendi HTTPS mirror'i de basarisiz olabilir;
# bootstrap icin gecici olarak HTTP mirror kullanilir (apk paket
# butunlugunu TLS'den bagimsiz kendi imza mekanizmasiyla dogrular).
RUN sed -i 's/https:/http:/' /etc/apk/repositories \
    && apk add --no-cache ca-certificates \
    && sed -i 's/http:/https:/' /etc/apk/repositories \
    && (if ls /usr/local/share/ca-certificates/extra/*.crt >/dev/null 2>&1 || ls /usr/local/share/ca-certificates/extra/*.pem >/dev/null 2>&1; then \
      cp /usr/local/share/ca-certificates/extra/*.crt /usr/local/share/ca-certificates/extra/*.pem /usr/local/share/ca-certificates/ 2>/dev/null; \
      update-ca-certificates; \
    fi)

COPY web/package.json web/package-lock.json ./
RUN npm ci

FROM node:24-alpine AS build
WORKDIR /app
COPY --from=deps /app/node_modules ./node_modules
COPY web/ .
# QODR-0160 — NEXT_PUBLIC_* degerleri Next.js tarafindan BUILD aninda istemci paketine gomulur;
# calisma zamani `environment` ayari tarayici kodunu etkilemez. Bu yuzden API adresi
# build arg olarak alinir (docker-compose.yml: web.build.args). API_PORT varsayilandan
# farkliysa arayuz aksi halde "API'ye ulasilamadi" hatasi verirdi.
ARG NEXT_PUBLIC_API_BASE_URL=http://localhost:8080
ENV NEXT_PUBLIC_API_BASE_URL=$NEXT_PUBLIC_API_BASE_URL
RUN npm run build

FROM node:24-alpine AS runtime
WORKDIR /app
ENV NODE_ENV=production
COPY --from=build /app/public ./public
COPY --from=build /app/.next ./.next
COPY --from=build /app/node_modules ./node_modules
COPY --from=build /app/package.json ./package.json
# QODR-0166 — ÇALIŞMA imajında npm'e gerek yok: taban imajla gelen npm'in kendi bağımlılıkları (cross-spawn, tar…)
# konteyner taramalarında (Trivy) CRITICAL bulgu üretiyordu. npm kaldırılır, Next doğrudan node ile başlatılır
# (saldırı yüzeyi de küçülür). Derleme aşamaları npm kullanmaya devam eder.
RUN rm -rf /usr/local/lib/node_modules/npm /usr/local/bin/npm /usr/local/bin/npx
EXPOSE 3000
CMD ["node", "node_modules/next/dist/bin/next", "start"]
