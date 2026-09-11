FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Qodrion.slnx ./
COPY src/Qodrion.Api/Qodrion.Api.csproj src/Qodrion.Api/
COPY src/Qodrion.Worker/Qodrion.Worker.csproj src/Qodrion.Worker/
RUN dotnet restore src/Qodrion.Api/Qodrion.Api.csproj
COPY src/ src/
RUN dotnet publish src/Qodrion.Api/Qodrion.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
ENTRYPOINT ["dotnet", "Qodrion.Api.dll"]
