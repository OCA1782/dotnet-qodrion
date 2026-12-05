# QODR-0173 — Build/Test doğrulaması taranan kodu `dotnet build/test` ile ÇALIŞTIRIR; bunun için çalışma zamanı imajı yetmez, SDK gerekir.
# Varsayılan imaj yalnızca runtime içerir ve BuildTest kapalıdır (BuildTest__Enabled=false): istenen doğrulama "Çalıştırılamadı" döner.
# Etkinleştirmek için: --build-arg RUNTIME_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0  VE  BuildTest__Enabled=true
# DİKKAT: güvenilmeyen kodu çalıştıracaksanız bu Worker'ı kendi izole ortamında (sırsız, kısıtlı ağ/disk) çalıştırın.
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime:10.0

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Opsiyonel kurumsal TLS proxy kok sertifikasi (bkz. infra/certs/README.md).
# Klasor bossa (varsayilan) bu adim no-op'tur.
COPY infra/certs/ /usr/local/share/ca-certificates/extra/
RUN if ls /usr/local/share/ca-certificates/extra/*.crt >/dev/null 2>&1 || ls /usr/local/share/ca-certificates/extra/*.pem >/dev/null 2>&1; then \
      cp /usr/local/share/ca-certificates/extra/*.crt /usr/local/share/ca-certificates/extra/*.pem /usr/local/share/ca-certificates/ 2>/dev/null; \
      update-ca-certificates; \
    fi

COPY Qodrion.slnx ./
COPY src/Qodrion.Api/Qodrion.Api.csproj src/Qodrion.Api/
COPY src/Qodrion.Worker/Qodrion.Worker.csproj src/Qodrion.Worker/
RUN dotnet restore src/Qodrion.Worker/Qodrion.Worker.csproj
COPY src/ src/
RUN dotnet publish src/Qodrion.Worker/Qodrion.Worker.csproj -c Release -o /app/publish --no-restore

FROM ${RUNTIME_IMAGE} AS runtime
WORKDIR /app

# QODR-0112 — build stage'deki ile aynı opsiyonel kurumsal TLS proxy kok
# sertifikasi, ama burada RUNTIME'da: process'in kendisi artik disari
# HTTPS cagrisi yapabiliyor (ör. OSV.dev), build-time trust bunu kapsamaz.
COPY infra/certs/ /usr/local/share/ca-certificates/extra/
RUN if ls /usr/local/share/ca-certificates/extra/*.crt >/dev/null 2>&1 || ls /usr/local/share/ca-certificates/extra/*.pem >/dev/null 2>&1; then \
      cp /usr/local/share/ca-certificates/extra/*.crt /usr/local/share/ca-certificates/extra/*.pem /usr/local/share/ca-certificates/ 2>/dev/null; \
      update-ca-certificates; \
    fi

# QODR-0151 — uzak Git repo taraması icin: Worker, verilen bir repo
# URL'sini (public veya PAT ile kimlik dogrulanmis) gecici bir klasore
# clone eder, tarar, sonra klonu siler. Bu, git CLI'nin bu imajda
# bulunmasini gerektirir (LibGit2Sharp yerine CLI tercih edildi — bkz.
# QODR-0151 plan notu: native binary bagimliligi eklemeden, Dockerfile
# uzerinde tam kontrolümüz var).
RUN apt-get update && apt-get install -y --no-install-recommends git && rm -rf /var/lib/apt/lists/*

# QODR-0169 — OPSİYONEL gerçek gitleaks: iki argüman da verilirse (sürüm + resmi checksums.txt'teki linux_x64 SHA256) indirilir ve
# SUM DOĞRULANARAK kurulur; biri eksikse hiçbir şey indirilmez (yerleşik kural seti yeter). Örn.:
#   --build-arg GITLEAKS_VERSION=8.30.1 --build-arg GITLEAKS_SHA256=<gitleaks_8.30.1_checksums.txt içindeki linux_x64.tar.gz değeri>
# Yalnızca linux/amd64. Checksum'u doğrulamadan (ya da kendiniz belirlemeden) bu ayarı kullanmayın.
ARG GITLEAKS_VERSION=
ARG GITLEAKS_SHA256=
RUN if [ -n "$GITLEAKS_VERSION" ] && [ -n "$GITLEAKS_SHA256" ]; then       apt-get update && apt-get install -y --no-install-recommends curl ca-certificates       && curl -sSfL -o /tmp/gitleaks.tgz "https://github.com/gitleaks/gitleaks/releases/download/v${GITLEAKS_VERSION}/gitleaks_${GITLEAKS_VERSION}_linux_x64.tar.gz"       && echo "${GITLEAKS_SHA256}  /tmp/gitleaks.tgz" | sha256sum -c -       && tar -xzf /tmp/gitleaks.tgz -C /usr/local/bin gitleaks && rm /tmp/gitleaks.tgz       && apt-get purge -y curl && rm -rf /var/lib/apt/lists/*;     fi

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Qodrion.Worker.dll"]
