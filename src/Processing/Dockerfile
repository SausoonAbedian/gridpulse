# Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Shared/GridPulse.Shared.csproj src/Shared/
COPY src/ServiceDefaults/GridPulse.ServiceDefaults.csproj src/ServiceDefaults/
COPY src/Processing/GridPulse.Processing.csproj src/Processing/
RUN dotnet restore src/Processing/GridPulse.Processing.csproj

COPY src/Shared/ src/Shared/
COPY src/ServiceDefaults/ src/ServiceDefaults/
COPY src/Processing/ src/Processing/
RUN dotnet publish src/Processing/GridPulse.Processing.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
# Pass --migrate to apply database migrations and exit.
ENTRYPOINT ["dotnet", "GridPulse.Processing.dll"]
