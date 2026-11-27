# Build context: repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Shared/GridPulse.Shared.csproj src/Shared/
COPY src/ServiceDefaults/GridPulse.ServiceDefaults.csproj src/ServiceDefaults/
COPY src/Simulator/GridPulse.Simulator.csproj src/Simulator/
RUN dotnet restore src/Simulator/GridPulse.Simulator.csproj

COPY src/Shared/ src/Shared/
COPY src/ServiceDefaults/ src/ServiceDefaults/
COPY src/Simulator/ src/Simulator/
RUN dotnet publish src/Simulator/GridPulse.Simulator.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "GridPulse.Simulator.dll"]
