# GridPulse

[![CI](https://github.com/SausoonAbedian/gridpulse/actions/workflows/ci.yml/badge.svg)](https://github.com/SausoonAbedian/gridpulse/actions/workflows/ci.yml)

Real-time energy meter telemetry platform built as .NET 10 microservices.
Simulated meters send voltage, current and frequency readings; the system
ingests them over HTTP, moves them through RabbitMQ, validates them, and stores
raw readings plus 1-minute aggregates in PostgreSQL/TimescaleDB.

> Status: **phase 3 of 6, core pipeline with tests, CI and observability.** Azure/Kubernetes,
> dashboard + Python anomaly service, and ETL + load tests follow in later phases.

## Architecture

```mermaid
flowchart LR
    sim["Simulator<br/>.NET worker<br/>N meters, X readings/s"]
    api["Ingestion API<br/>ASP.NET Core minimal API<br/>POST /readings"]
    mq[("RabbitMQ<br/>readings-batch queue")]
    proc["Processing<br/>.NET worker<br/>validate, aggregate, store"]
    db[("PostgreSQL 16 + TimescaleDB<br/>readings (hypertable)<br/>reading_aggregates_1m")]
    mig["migrate<br/>one-shot EF Core job"]

    sim -- "HTTP batches (JSON)" --> api
    api -- "ReadingsBatchReceived<br/>(MassTransit)" --> mq
    mq --> proc
    proc -- "one transaction per batch" --> db
    mig -. "schema" .-> db

    subgraph obs [Observability]
        otel["OpenTelemetry Collector"]
        jaeger["Jaeger<br/>traces"]
        prom["Prometheus<br/>metrics"]
        graf["Grafana<br/>dashboard"]
        otel --> jaeger
        prom -- "scrape" --> otel
        graf --> prom
    end

    sim & api & proc -. "OTLP traces + metrics" .-> otel
    prom -. "scrape queue depth" .-> mq
```

| Service | Path | Port (host) | What it does |
| --- | --- | --- | --- |
| Simulator | `src/Simulator` | 5082 | Generates readings for N meters at a fixed rate and POSTs them in batches. |
| Ingestion API | `src/Ingestion.Api` | 5080 | Checks each batch's structure, publishes it to the broker, returns `202 Accepted`. |
| Processing | `src/Processing` | 5081 | Consumes batches, checks values are physically plausible, writes raw rows and 1-minute aggregates. |
| Shared | `src/Shared` | n/a | `MeterReading` record and message contracts. |
| ServiceDefaults | `src/ServiceDefaults` | n/a | Serilog, OpenTelemetry, health endpoints and correlation-id rules shared by all services. |
| PostgreSQL + TimescaleDB | image `timescale/timescaledb:2.17.2-pg16` | 5433 | Storage. |
| RabbitMQ | image `rabbitmq:4.0-management` | 5672, UI 15672 | Broker. |
| OpenTelemetry Collector | image `otel/opentelemetry-collector-contrib` | 4317, 4318 | Receives OTLP from all services; traces to Jaeger, metrics to Prometheus. |
| Jaeger | image `jaegertracing/jaeger` | 16686 | Trace storage and UI. |
| Prometheus | image `prom/prometheus` | 9090 | Metrics storage. |
| Grafana | image `grafana/grafana` | 3000 | Provisioned "GridPulse pipeline" dashboard. |

Every service exposes `GET /health` (includes broker and database checks) and
`GET /health/live` (process only).

## Run it

Requirements: Docker Desktop. The .NET 10 SDK is only needed to build or test outside Docker.

```powershell
docker compose up --build
```

That builds the three service images, starts Postgres, RabbitMQ and the observability
stack, runs the database migration as a one-shot container, then starts processing,
ingestion and the simulator. No manual steps.

| Open | URL |
| --- | --- |
| Grafana dashboard (no login) | http://localhost:3000 |
| Jaeger traces | http://localhost:16686 |
| Prometheus | http://localhost:9090 |
| RabbitMQ (`gridpulse` / `gridpulse`) | http://localhost:15672 |

Check it is working:

```powershell
# rows arriving (about 1,000 more each second at the default rate)
docker compose exec postgres psql -U gridpulse -d gridpulse -c "SELECT count(*) FROM readings;"

# latest 1-minute aggregates
docker compose exec postgres psql -U gridpulse -d gridpulse -c "SELECT meter_id, bucket, reading_count, voltage_sum / reading_count AS voltage_avg, voltage_min, voltage_max FROM reading_aggregates_1m ORDER BY bucket DESC LIMIT 5;"
```

Send your own batch with a correlation id, then find it in Jaeger:

```powershell
$ts = (Get-Date).ToUniversalTime().ToString("o")
Invoke-WebRequest http://localhost:5080/readings -Method Post -ContentType application/json -Headers @{ 'X-Correlation-ID' = 'my-test-1' } -Body "[{`"meterId`":`"meter-9999`",`"timestamp`":`"$ts`",`"voltage`":231.2,`"current`":12.4,`"frequency`":50.01}]"
```

In Jaeger, pick service `ingestion-api` and search tags for `gridpulse.correlation_id=my-test-1`.

Change the load with environment variables (or a `.env` file, see `.env.example`):

```powershell
$env:SIM_RATE=5000; docker compose up -d simulator
```

Stop with `docker compose down` (add `-v` to delete the database volume).

## Build and test without Docker

```powershell
dotnet build
dotnet test                                        # everything; integration tests need Docker running
dotnet test --filter "Category!=Integration"       # unit tests only, no Docker
```

| Project | Kind | Covers |
| --- | --- | --- |
| `tests/GridPulse.Ingestion.Api.Tests` | unit | Batch validation; correlation-id rules; the endpoint in memory with MassTransit's test harness in place of RabbitMQ |
| `tests/GridPulse.Processing.Tests` | unit | Plausibility rules, parallel vs sequential validation, minute aggregation and merging, metric recording, SQL span names |
| `tests/GridPulse.Simulator.Tests` | unit | Generator rate, unique timestamps, determinism, value ranges |
| `tests/GridPulse.IntegrationTests` | integration | Real TimescaleDB and RabbitMQ in containers (Testcontainers), real EF Core migrations |

The integration tests start one TimescaleDB and one RabbitMQ container per run and cover:

- **Storage:** raw rows and aggregates written in one transaction; a redelivered batch changes
  nothing; a partly duplicate batch adds only the new readings to aggregates; 16 concurrent
  batches on the same meters and minute finish without deadlocks or lost counts; `readings` is
  a hypertable.
- **End to end:** the real ingestion API and processing service run in memory against the
  containers. Readings POSTed over HTTP land in Postgres with correct aggregates, implausible
  readings are dropped, and posting the same readings twice stores and counts them once.

Each test uses its own meter-id prefix, so tests share one database and still run in parallel.

## CI

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs on every push and pull request:

1. **Build and test:** restore, Release build (warnings are errors), all tests including the
   Testcontainers suite, `.trx` results uploaded as an artifact.
2. **Docker image:** builds each service's Dockerfile with BuildKit layer caching. Images are
   not pushed yet; pushing to Azure Container Registry comes with the deployment phase.
3. **Compose file is valid:** `docker compose config`.

## Observability

**One trace per request, API to database.** W3C trace context flows over HTTP and through
MassTransit message headers, so one `POST /readings` is one trace:

```
ingestion-api  POST /readings
ingestion-api    GridPulse.Shared.Messages:ReadingsBatchReceived send
processing         readings-batch receive
processing           readings-batch process
processing             persist readings
processing               INSERT readings
processing               INSERT reading_aggregates_1m
```

That is a real trace from the local stack. The simulator's HTTP client span is the root when
the simulator sends the request. Database spans are named after the statement, not the
generic `postgresql`.

**Correlation ids.** A client can send `X-Correlation-ID`; the API echoes it, sets it as a span
tag (`gridpulse.correlation_id`, alongside `gridpulse.batch_id`), and carries it in a message
header to processing. Both services put `CorrelationId` and `BatchId` on every log line written
while handling that batch. Ids that are not 1-64 safe characters are replaced by the batch id,
which keeps log injection and oversized headers out.

**Structured logs.** Serilog writes one JSON object per line in containers (readable text when
`ASPNETCORE_ENVIRONMENT=Development`). Each event carries `@tr`/`@sp`, the trace and span id, so
a log line leads straight to its trace. Logging calls use `[LoggerMessage]` source generators;
successful requests and per-batch summaries log at Debug to keep the hot path quiet.

**Metrics.** Custom instruments, exported over OTLP:

| Metric | Type | Meaning |
| --- | --- | --- |
| `gridpulse.ingestion.readings` | counter | Readings accepted by the API |
| `gridpulse.ingestion.batches` | counter, `outcome` | Batches accepted or rejected |
| `gridpulse.processing.readings` | counter, `outcome`, `reason` | Inserted, duplicate, or rejected (with reason) |
| `gridpulse.processing.batch.duration` | histogram (s) | Validate + persist time per batch |
| `gridpulse.pipeline.latency` | histogram (s) | API acceptance to database commit |

Plus ASP.NET Core, HttpClient, .NET runtime, MassTransit and Npgsql metrics, and RabbitMQ
queue depth from its Prometheus plugin. Histograms use second-based bucket boundaries
(OpenTelemetry's defaults suit milliseconds).

**Dashboard.** Grafana opens on "GridPulse pipeline": ingested and stored readings/s, pipeline
latency p50/p95/p99, processing time per batch, `POST /readings` duration, queue backlog, and
rejected readings by reason. It is provisioned from `deploy/compose/grafana`, so it is
identical on every machine.

**Why a collector.** Services only know `OTEL_EXPORTER_OTLP_ENDPOINT`. Which backends receive
the data is collector configuration, so moving to Azure Monitor changes config, not code. With
no endpoint set (tests, plain `dotnet run`) instrumentation stays on and nothing is exported.

## Design decisions

**Batches, not single readings, on the wire.** The simulator posts up to 500 readings per
request, and the API publishes one message per request. At 10k readings/s that is about 20
HTTP calls and 20 broker messages a second instead of 10,000.

**Validation in two places, for two reasons.** The API rejects malformed requests (missing
fields, empty meter id, non-finite numbers) with a `400`, so a broken client finds out right
away. Missing JSON fields fail binding (`RespectRequiredConstructorParameters`) instead of
arriving as `0`. Processing checks physical plausibility (voltage, current and frequency
ranges, clock skew, max age) and drops implausible readings with a count per reason. Batches
of 2,048 readings or more are validated with `Parallel.For`. The output keeps input order,
so results do not depend on thread scheduling.

**Idempotent writes.** RabbitMQ delivers at least once, and HTTP clients retry, so a
reading can arrive twice. Raw rows are inserted with `ON CONFLICT (meter_id, ts) DO NOTHING
RETURNING ...`, and only the rows actually inserted feed the aggregate upsert, all in one
transaction. A redelivered batch changes nothing, and aggregates never double count.

**Aggregates store sums, not averages.** `reading_aggregates_1m` keeps count, sum, min and
max per meter per minute. Partial aggregates from different batches merge exactly
(`sum + sum`, `LEAST`, `GREATEST`) in the upsert; the average is `sum / count` at read time.

**Deadlock avoidance.** Several consumers can upsert the same `(meter, minute)` rows at once.
The upsert sorts rows by key, so every transaction takes row locks in the same order.
Transient failures are retried with exponential backoff (MassTransit `UseMessageRetry`);
after 5 attempts the message goes to the `readings-batch_error` queue.

**Set-based SQL on the hot path, EF Core for the schema.** EF Core owns the model and
migrations. The write path uses Npgsql directly with array parameters (`unnest`): one round
trip per statement, no change tracking.

**TimescaleDB hypertable.** `readings` is partitioned into 1-day chunks on `ts`, so retention
and compression can work on whole chunks later. The primary key `(meter_id, ts)` includes
the time column, as hypertables require.

**Migrations as a separate step.** `processing --migrate` applies migrations and exits.
Compose runs it before processing starts, so scaled-out consumers never race on schema
changes. The same image serves both roles.

**MassTransit 8.x.** v9 needs a commercial license; v8 is Apache-2.0.

### Known trade-offs

- If the ingestion API publishes before the processing service has declared its queue (first
  start of an empty broker), those messages have nowhere to go. Processing does not report
  itself started until its queue exists (`WaitUntilStarted`), and compose and the tests start
  processing first. A queue declared by the deployment itself, or the outbox pattern, would
  close the gap fully.
- The simulator drops a batch when the API is unreachable instead of buffering it. It is a
  load source, and a stalled source would distort throughput measurements.
- Every request is traced (no sampling). That is fine at local rates of about 20 batches/s;
  a production deployment would sample in the collector (tail sampling keeps errors and slow
  traces).
- Logs go to the console only. There is no local log store; in Azure, container logs go to
  Log Analytics.

## Repository layout

```
src/Shared          contracts
src/ServiceDefaults logging, tracing, metrics, health (shared by all services)
src/Simulator       load source
src/Ingestion.Api   HTTP -> broker
src/Processing      broker -> validation -> Postgres (+ EF Core migrations in Data/Migrations)
tests/              xUnit unit tests per service + Testcontainers integration tests
.github/workflows   CI
deploy/compose      docker-compose.yml (root compose.yaml includes it), collector,
                    Prometheus and Grafana config
```
