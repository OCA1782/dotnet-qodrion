FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Qodrion.slnx ./
COPY src/Qodrion.Api/Qodrion.Api.csproj src/Qodrion.Api/
COPY src/Qodrion.Worker/Qodrion.Worker.csproj src/Qodrion.Worker/
RUN dotnet restore src/Qodrion.Worker/Qodrion.Worker.csproj
COPY src/ src/
RUN dotnet publish src/Qodrion.Worker/Qodrion.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Qodrion.Worker.dll"]
