FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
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

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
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

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Qodrion.Worker.dll"]
