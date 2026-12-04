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
RUN dotnet restore src/Qodrion.Api/Qodrion.Api.csproj
COPY src/ src/
RUN dotnet publish src/Qodrion.Api/Qodrion.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app

# QODR-0112 — build stage'deki ile aynı opsiyonel kurumsal TLS proxy kok
# sertifikasi, ama burada RUNTIME'da: process'in kendisi disari HTTPS
# cagrisi yapiyor (Anthropic/OpenAI/OSV.dev), build-time trust bunu kapsamaz.
COPY infra/certs/ /usr/local/share/ca-certificates/extra/
RUN if ls /usr/local/share/ca-certificates/extra/*.crt >/dev/null 2>&1 || ls /usr/local/share/ca-certificates/extra/*.pem >/dev/null 2>&1; then \
      cp /usr/local/share/ca-certificates/extra/*.crt /usr/local/share/ca-certificates/extra/*.pem /usr/local/share/ca-certificates/ 2>/dev/null; \
      update-ca-certificates; \
    fi

COPY --from=build /app/publish .
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
ENTRYPOINT ["dotnet", "Qodrion.Api.dll"]
