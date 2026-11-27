# Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, in its own layer, so code edits do not invalidate the package cache.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Shared/GridPulse.Shared.csproj src/Shared/
COPY src/ServiceDefaults/GridPulse.ServiceDefaults.csproj src/ServiceDefaults/
COPY src/Ingestion.Api/GridPulse.Ingestion.Api.csproj src/Ingestion.Api/
RUN dotnet restore src/Ingestion.Api/GridPulse.Ingestion.Api.csproj

COPY src/Shared/ src/Shared/
COPY src/ServiceDefaults/ src/ServiceDefaults/
COPY src/Ingestion.Api/ src/Ingestion.Api/
RUN dotnet publish src/Ingestion.Api/GridPulse.Ingestion.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# Built-in non-root user of the .NET images (UID 1654).
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "GridPulse.Ingestion.Api.dll"]
