# GridPulse

Real-time energy meter telemetry platform. Portfolio project for a senior .NET backend engineer.

## Architecture
- src/Simulator        .NET 10 worker: N virtual meters, configurable readings/sec (1k-10k)
- src/Ingestion.Api    ASP.NET Core minimal API: POST /readings (batch), validates, publishes to broker
- src/Processing       .NET 10 worker: consumes, parallel validation, 1-min aggregates, writes DB, pushes SignalR
- src/Anomaly          Python 3.12 FastAPI: rolling z-score per meter, called by Processing over HTTP
- src/Dashboard        React + TypeScript (Vite): live chart via SignalR, history view via REST
- src/Etl              .NET 10 job: nightly load into star schema (fact_reading, dim_meter, dim_time)
- src/Shared           contracts (MeterReading record), message types
- src/ServiceDefaults  AddServiceDefaults()/MapDefaultEndpoints(): Serilog, OpenTelemetry, health, correlation ids
- deploy/compose       docker-compose for local run
- deploy/k8s           Helm chart
- deploy/azure         Bicep: Container Apps env, Postgres Flexible Server, Service Bus, Key Vault, App Insights
- tests/               xUnit unit + integration (Testcontainers), k6 load tests

## Stack rules
- .NET 10, C# 14 (the .NET 10 default), nullable enabled, warnings as errors
- Messaging via MassTransit 8.x (Apache-2.0; v9 needs a commercial license, do not upgrade); RabbitMQ locally, Azure Service Bus in Azure (config switch)
- PostgreSQL 16 + TimescaleDB for readings (EF Core + Npgsql); SQL Server only for the ETL star schema
- Serilog structured logs, OpenTelemetry traces/metrics, health checks on every service
- Telemetry leaves services only as OTLP (OTEL_EXPORTER_OTLP_ENDPOINT); backends are collector config
- Logging uses [LoggerMessage] source-generated methods (CA1848 is enforced)
- Config via appsettings + env vars; secrets never committed
- Package versions live in Directory.Packages.props (central package management)

## Working rules
- Work only on the phase you are given. Finish it, run every test, then stop.
- After each phase: `docker compose up` must start the whole system with no manual steps.
- Every service gets a Dockerfile (multi-stage, non-root).
- Write tests with the code, not after.
- Update README.md each phase: what exists, how to run it, architecture diagram (Mermaid).
- Never invent benchmark numbers. Only write numbers produced by k6 runs.
- Commit with clear messages at the end of the phase.
- No AI attribution in commits or PRs (no Co-Authored-By trailer). Commits carry only the owner's name.
