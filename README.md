# Bookism Web API (.NET 10)

A clean, production-ready RESTful Web API boilerplate built on **ASP.NET Core 10 (.NET 10)** using a simplified **2-project Vertical Slice (`Features/`)** structure and a **2027 S-Tier .NET stack**: **EF Core + Dapper**, **FusionCache** (L1 Memory + L2 Redis 7), **OpenAPI 3.1 + Scalar**, **Serilog** canonical wide-event logging, **OpenTelemetry**, **Microsoft.Extensions.Http.Resilience**, and **Shouldly**.

---

## Architecture & Core Technologies

- **Framework & Structure**: **ASP.NET Core 10 (`net10.0`)** organized into just **2 projects**:
  - `src/Bookism.Api` — Single Web API project with:
    - `Features/Auth` — Registration, login, JWT session lifecycle.
    - `Features/Books` — Books, authors, publishers, categories, formats, and soft-delete management.
    - `Features/Todos` — User-scoped personal tasks.
    - `Common/` — Envelopes, wide-event logging, correlation middleware, exception filter, health probes, and `FusionCache` service.
    - `Data/AppDbContext.cs` — Single EF Core `DbContext` mapping to PostgreSQL `snake_case` tables.
  - `tests/Bookism.Tests` — Single xUnit test project (**xUnit**, **Moq**, **Shouldly**, **EF Core InMemory**) covering `Common/` and `Features/`.
- **Data Access Layer (Hybrid CQS)**:
  - **Entity Framework Core** (`10.0.16`, `Npgsql` `10.0.4`): Domain persistence, transactional mutations, and schema mappings.
  - **Dapper** (`2.1.89`): High-throughput read queries and zero-tracking overhead.
- **API Documentation**:
  - **Microsoft.AspNetCore.OpenApi** (`10.*`) + **Scalar.AspNetCore** (`3.6.0`) — OpenAPI 3.1 contract and interactive API reference (replaces Swashbuckle).
- **Database**: PostgreSQL 17 with `snake_case` naming conventions.
- **Caching**: **ZiggyCreatures.FusionCache** (`2.11.0`) — L1 in-memory + L2 Redis 7 (`StackExchange.Redis`), stampede protection, and fail-safe fallback.
- **Resilience**: **Microsoft.Extensions.Http.Resilience** (`11.1.0`) — standard resilience handler for outgoing `HttpClient` (Polly v8 transitively, no direct OSMF fee).
- **Observability & Logging**:
  - **Serilog** (`10.*`, `CompactJsonFormatter`) + **Wide Events (Canonical Log Lines)** — single context-rich JSON event per HTTP request emitted by `WideEventMiddleware` (`Bookism.Canonical`), enriched via scoped `IWideEventContext`.
  - **OpenTelemetry** (`1.22.0`) — ASP.NET Core & `HttpClient` traces/metrics (OTLP exporter enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set).
  - **Correlation Tracing**: `X-Request-ID` propagation via `CorrelationMiddleware`.
- **Rate Limiting & Security**:
  - Native ASP.NET Core rate limiting (`auth-policy`: 10 req/min, `public-policy`: 60 req/min).
  - JWT Bearer Token in `HttpOnly` cookies with `ValidateOnStart`, BCrypt hashing, and role/ownership authorization.
- **Validation & Envelopes**: FluentValidation (`422 Unprocessable Entity`) and standardized `{ message, data, meta }` / `{ error }` JSON envelopes.
- **Health Checks**: Segregated probes (`/health/live`, `/health/ready`, `/health/startup`, `/health/dependencies`).
- **Containerization & CI/CD**: Multi-stage `Dockerfile`, `docker-compose.yml`, and GitHub Actions CI pipeline.

---

## Directory Structure

```text
├── src/
│   └── Bookism.Api/
│       ├── Bookism.Api.csproj
│       ├── AGENTS.md                 # AI agent instructions for Bookism.Api
│       ├── Program.cs
│       ├── appsettings.json
│       ├── Data/AppDbContext.cs      # Single EF Core DbContext
│       ├── Common/                   # Dto, Filters, Health, Logging, Middleware, Options, Services
│       └── Features/                 # Vertical Slices (Auth, Books, Todos)
├── tests/
│   └── Bookism.Tests/
│       ├── Bookism.Tests.csproj
│       ├── AGENTS.md                 # AI agent instructions for Bookism.Tests
│       ├── Common/
│       └── Features/
├── guides/                           # Technical cheatsheets & seed SQL
├── lmf/                              # Completed step-by-step tutorials
├── ARCHITECTURE.md                   # Self-contained architecture reference
├── AGENTS.md                         # Lightweight root AI agent instructions
├── bookism.sln                       # Solution with 2 projects
├── global.json                       # Pinned .NET 10 SDK version
├── Dockerfile                        # Multi-stage container build
├── docker-compose.yml                # PostgreSQL 17 + Redis 7 + API
└── bookism.http                      # HTTP request scratchpad
```

---

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (pinned in [`global.json`](global.json))
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) or Docker Engine + Docker Compose

### Running with Docker Compose
```bash
cp .env.example .env
docker compose up -d --build
curl -i http://localhost:5164/health/ready
docker exec -i bookism_postgres psql -U postgres -d bookshelf < guides/seed_data.sql
```

### Running Locally
```bash
docker compose up -d postgres redis
dotnet restore bookism.sln
dotnet run --project src/Bookism.Api
```
OpenAPI 3.1 document (`/openapi/v1.json`) and **Scalar** interactive API reference (`/scalar/v1`) are available in development mode.

---

## Running Tests
```bash
dotnet test bookism.sln -c Release
dotnet test bookism.sln --collect:"XPlat Code Coverage"
```

---

## Documentation & Guides
- **[ARCHITECTURE.md](ARCHITECTURE.md)** — Complete self-contained architecture reference (diagrams, data flow, security, observability, risks).
- **[AGENTS.md](AGENTS.md)** — Hierarchical AI coding agent instructions ([API](src/Bookism.Api/AGENTS.md), [Tests](tests/Bookism.Tests/AGENTS.md)).
- **[guides/README.md](guides/README.md)** — Technical cheatsheets & full-feature guide:
  - [`cheatsheet-vertical-slice.md`](guides/cheatsheet-vertical-slice.md) — 2-project `Features/` + `Common/` + `AppDbContext` structure
  - [`cheatsheet-controllers.md`](guides/cheatsheet-controllers.md) — RESTful API conventions, envelopes, and health probes
  - [`cheatsheet-ef-dapper.md`](guides/cheatsheet-ef-dapper.md) — Hybrid CQS (EF Core + Dapper)
  - [`cheatsheet-caching-security.md`](guides/cheatsheet-caching-security.md) — Caching, JWT `ValidateOnStart`, Rate Limiting
  - [`cheatsheet-logging.md`](guides/cheatsheet-logging.md) — Wide-Event Logging (Canonical Log Lines) with Serilog
  - [`cheatsheet-testing.md`](guides/cheatsheet-testing.md) — `Bookism.Tests` (xUnit, Moq, Shouldly), `IsRelational()` guard, integration blueprint
  - [`cheatsheet-background-and-observability.md`](guides/cheatsheet-background-and-observability.md) — Channels, Polly v8, OutputCache, OpenTelemetry
  - [`guide-full-feature-book-reviews.md`](guides/guide-full-feature-book-reviews.md) — End-to-end guide for adding a new feature (`Reviews`)
- **[lmf/README.md](lmf/README.md)** — Completed step-by-step tutorials.
- **[bookism.http](bookism.http)** — IDE HTTP scratchpad for manual endpoint testing.
