# Bookism Web API (.NET 10 Modular Monolith)

An enterprise-ready RESTful Web API built on **ASP.NET Core 10 (.NET 10)** using an assembly-enforced **Modular Monolith** architecture, featuring hybrid data access (**Entity Framework Core** + **Dapper**), distributed caching with **Redis** (graceful database fallback), **Wide-Event Logging (Canonical Log Lines)**, native **Rate Limiting**, standardized JSON response envelopes, and segregated Kubernetes health check probes.

---

## Architecture & Core Technologies

- **Framework & Architecture**: **ASP.NET Core 10 (`net10.0`)** structured as a multi-project **Modular Monolith** with assembly-enforced bounded contexts ([ADR-0001](docs/adr/0001-modular-monolith-boundaries.md), [CONTEXT-MAP.md](CONTEXT-MAP.md)):
  - `Bookism.Modules.Identity` — Account registration, authentication, JWT session lifecycle.
  - `Bookism.Modules.Catalog` — Books, authors, publishers, categories, formats, and soft-delete management.
  - `Bookism.Modules.Todos` — User-scoped reading-related tasks.
  - `Bookism.Shared` — Shared envelopes, wide-event logging, correlation middleware, exception filter, and Redis cache service.
  - `Bookism.Api` — Composition root (`Program.cs`), middleware pipeline, and health check probes.
- **Data Access Layer (Hybrid CQS)**:
  - **Entity Framework Core**: Domain persistence, transactional mutations, and database schema migrations.
  - **Dapper**: High-throughput read queries, projections, and zero-tracking overhead.
- **Database**: PostgreSQL 17 with `snake_case` naming conventions.
- **Cache Engine**: Redis 7 (Cache-aside pattern with graceful database bypass on timeout or outage).
- **Observability & Logging**:
  - **Wide Events (Canonical Log Lines)**: Single context-rich JSON log line per HTTP request emitted in `WideEventMiddleware` (`Bookism.Canonical`), enriched via scoped `IWideEventContext` and `ServiceMetadataOptions`.
  - **Correlation Tracing**: `X-Request-ID` propagation via `CorrelationMiddleware`.
- **Rate Limiting & Abuse Protection**:
  - Native ASP.NET Core rate limiting (`Microsoft.AspNetCore.RateLimiting`).
  - Strict policy (`auth-policy`: 10 req/min) on authentication endpoints.
  - Public policy (`public-policy`: 60 req/min) on catalog endpoints with standardized `429 Too Many Requests` and `Retry-After` headers.
- **Authentication & Security**:
  - JWT Bearer Token stored in `HttpOnly` cookies, with startup configuration validation (`ValidateOnStart`).
  - BCrypt password hashing and role-based / ownership authorization.
  - Swagger UI integrated with Bearer token authorization.
- **Validation & Envelopes**: FluentValidation with structured `422 Unprocessable Entity` mapping and standardized `{ message, data, meta }` / `{ error }` JSON envelopes.
- **Health Checks**: Segregated probes (`/health/live`, `/health/ready`, `/health/startup`, `/health/dependencies`) with `503` on database outage and `206 DEGRADED` on Redis degradation.
- **Containerization & CI/CD**: Multi-stage `Dockerfile`, `docker-compose.yml`, and GitHub Actions CI pipeline (`.NET 10`, OpenCover/Cobertura coverage, Docker build validation).

---

## Directory Structure

```text
├── src/
│   ├── Bookism.Api/                  # Composition root (Program.cs, HealthController, appsettings)
│   ├── Bookism.Shared/               # Shared DTO envelopes, WideEventMiddleware, CacheService, Filters
│   └── Modules/
│       ├── Bookism.Modules.Identity/ # Identity bounded context (AuthController, AuthService, IdentityDbContext)
│       ├── Bookism.Modules.Catalog/  # Catalog bounded context (BookController, BookService, CatalogDbContext)
│       └── Bookism.Modules.Todos/    # Todos bounded context (TodoController, TodoService, TodosDbContext)
├── tests/
│   ├── Bookism.Api.Tests/            # API & HealthController tests
│   ├── Bookism.Architecture.Tests/   # Assembly isolation tests (ModuleBoundaryTests)
│   ├── Bookism.Shared.Tests/         # Middleware, filter, and cache service tests
│   └── Modules/                      # Unit tests per bounded-context module
├── docs/adr/                         # Architecture Decision Records (ADR-0001)
├── guides/                           # Technical cheatsheets & seed SQL
├── lmf/                              # Step-by-step pedagogical implementation guides
├── .github/workflows/                # GitHub Actions CI workflow (ci.yml)
├── bookism.sln                       # Solution file
├── global.json                       # Pinned .NET 10 SDK version
├── Dockerfile                        # Multi-stage container build (build, migrator, final)
├── docker-compose.yml                # PostgreSQL 17 + Redis 7 + Migration Runner + API
├── .env.example                      # Environment variables template
└── bookism.http                      # HTTP request scratchpad for endpoint testing
```

---

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (pinned in [`global.json`](global.json))
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) or Docker Engine (v24+) & Docker Compose (v2+)
- [Git](https://git-scm.com/)

---

### Running with Docker Compose (Recommended)

1. **Prepare the environment configuration**:
   ```bash
   cp .env.example .env
   ```
   *Adjust port or credentials in `.env` if necessary (default API port: `5164`).*

2. **Build and start all containers**:
   ```bash
   docker compose up -d --build
   ```

3. **Verify container status**:
   ```bash
   docker compose ps
   ```
   *Startup sequence:*
   - `postgres` (17-alpine) and `redis` (7-alpine) start first and undergo health checks.
   - The ephemeral `migration` container applies pending EF Core migrations to PostgreSQL, then exits cleanly with code `0`.
   - The `api` container starts once database, Redis, and migrations are ready.

4. **Verify Health Check Probes**:
   ```bash
   # Liveness probe (verifies application process only)
   curl -i http://localhost:5164/health/live

   # Readiness probe (verifies database and Redis availability)
   curl -i http://localhost:5164/health/ready
   ```

5. **Import Starter Seed Data (Optional)**:
   ```bash
   docker exec -i bookism_postgres psql -U postgres -d bookshelf < guides/seed_data.sql
   ```

6. **Stop Services**:
   ```bash
   docker compose down
   # To remove persistent database and cache volumes as well:
   docker compose down -v
   ```

---

### Running Locally on the Host Machine

1. **Start database and cache dependencies**:
   ```bash
   docker compose up -d postgres redis
   ```

2. **Restore starter seed data (Optional)**:
   ```bash
   PGPASSWORD=postgres psql -h localhost -p 5432 -U postgres -d bookshelf -f guides/seed_data.sql
   ```

3. **Restore dependencies and run the API**:
   ```bash
   dotnet restore bookism.sln
   dotnet run --project src/Bookism.Api
   ```
   The API will listen on the configured endpoint URLs (e.g., `http://localhost:5164` or `https://localhost:7164`).
   Swagger documentation is available in development mode at `/swagger`.

---

## Running Tests

This project includes unit and architecture test suites utilizing **xUnit**, **Moq**, **FluentAssertions**, and **Coverlet**:

```bash
# Run all tests across the solution
dotnet test bookism.sln

# Run tests and collect code coverage (OpenCover format)
dotnet test bookism.sln --collect:"XPlat Code Coverage"
```

---

## CI Pipeline (Continuous Integration)

The CI workflow is defined in [`.github/workflows/ci.yml`](.github/workflows/ci.yml) and triggers automatically on `push` and `pull_request` targeting `main`/`master`:

1. **Job `build-and-test`**:
   - Provisions .NET 10 SDK (`10.0.x`) on `ubuntu-latest`.
   - Caches NuGet dependencies and builds `bookism.sln` in `Release` mode.
   - Executes all tests with Code Coverage collection (`opencover` and `cobertura`) and uploads coverage artifacts.
2. **Job `docker-validation`**:
   - Validates multi-stage Dockerfile builds for both the `final` (runtime image) and `migrator` (migration runner) targets prior to deployment.

---

## Architecture & Technical Documentation

- **[CONTEXT-MAP.md](CONTEXT-MAP.md)**: Bounded contexts (`Identity`, `Catalog`, `Todos`) and their relationships.
- **[docs/adr/0001-modular-monolith-boundaries.md](docs/adr/0001-modular-monolith-boundaries.md)**: Rationale for assembly-enforced Modular Monolith boundaries.
- **[guides/README.md](guides/README.md)**: Index of engineering cheatsheets:
  - [`cheatsheet-modular-monolith.md`](guides/cheatsheet-modular-monolith.md)
  - [`cheatsheet-controllers.md`](guides/cheatsheet-controllers.md)
  - [`cheatsheet-ef-dapper.md`](guides/cheatsheet-ef-dapper.md)
  - [`cheatsheet-caching-security.md`](guides/cheatsheet-caching-security.md)
  - [`cheatsheet-logging.md`](guides/cheatsheet-logging.md)
  - [`cheatsheet-testing.md`](guides/cheatsheet-testing.md)
  - [`cheatsheet-background-and-observability.md`](guides/cheatsheet-background-and-observability.md)
- **[bookism.http](bookism.http)**: Scratchpad for testing API endpoints directly from your IDE.
