# Architecture Overview

**Bookism** is a RESTful backend Web API built with **ASP.NET Core 10 (`net10.0`)** that manages user authentication, a personal book catalog (books, authors, publishers, categories, formats), and user-scoped todo items. It is consumed by HTTP clients (CORS configured for `http://localhost:5173` during local development) and exposes an OpenAPI 3.1 contract with a Scalar interactive reference UI in development mode.

The repository uses a simplified **2-project Vertical Slice (`Features/`)** architecture (`src/Bookism.Api` + `tests/Bookism.Tests`) designed to stay approachable for solo/personal development while retaining production-grade patterns: Hybrid CQS (EF Core + Dapper), L1/L2 caching (`FusionCache` + Redis 7), canonical wide-event logging (`Serilog` + `WideEventMiddleware`), `OpenTelemetry`, resilient HTTP defaults (`Microsoft.Extensions.Http.Resilience`), native rate limiting, and segregated health probes.

---

## 1. Project Structure

```text
bookism/
├── bookism.sln                        # Solution containing 2 projects (Bookism.Api + Bookism.Tests)
├── global.json                        # Pins .NET SDK 10.0.405 (rollForward: latestFeature)
├── Dockerfile                         # Multi-stage build (build, migrator, final alpine non-root)
├── docker-compose.yml                 # Local orchestration: postgres:17, redis:7, migration, api
├── .env.example                       # Template for runtime ports, DB, Redis, and JWT secrets
├── .github/workflows/ci.yml           # GitHub Actions CI: build, test + coverage, Docker validation
├── bookism.http                       # IDE HTTP request scratchpad
├── README.md                          # Quick-start guide and documentation index
├── ARCHITECTURE.md                    # Self-contained architecture reference (this file)
├── AGENTS.md                          # Lightweight root instructions for AI coding agents
├── guides/                            # Topic-specific cheatsheets, full-feature guide, seed SQL
├── lmf/                               # Completed step-by-step implementation tutorials
├── scripts/run-sonar.sh               # Local SonarQube execution script
├── src/
│   └── Bookism.Api/                   # Single ASP.NET Core 10 Web API project
│       ├── Bookism.Api.csproj         # Centralized NuGet dependencies
│       ├── Program.cs                 # Composition root: DI, Serilog, OTel, Auth, RateLimiter, OpenAPI
│       ├── appsettings.json           # Default configuration (DB, Redis, JWT placeholder, Serilog levels)
│       ├── appsettings.Development.json
│       ├── Data/
│       │   └── AppDbContext.cs        # Single EF Core DbContext (snake_case PostgreSQL tables)
│       ├── Common/                    # Cross-cutting infrastructure
│       │   ├── Dto/ApiResponse.cs     # Unified success, pagination, error, and health envelopes
│       │   ├── Filters/ApiExceptionFilter.cs
│       │   ├── Health/HealthController.cs
│       │   ├── Logging/WideEventContext.cs
│       │   ├── Middleware/CorrelationMiddleware.cs
│       │   ├── Middleware/WideEventMiddleware.cs
│       │   ├── Options/ServiceMetadataOptions.cs
│       │   └── Services/CacheService.cs
│       └── Features/                  # Vertical slices by domain
│           ├── Auth/                  # Controllers, Dto, Models, Options, Services, Validators
│           ├── Books/                 # Controllers, Dto, Models, Services, Validators
│           └── Todos/                 # Controllers, Dto, Models, Services, Validators
└── tests/
    └── Bookism.Tests/                 # Single xUnit + Moq + Shouldly test project
        ├── Bookism.Tests.csproj
        ├── Common/                    # Tests for Health, Filters, Middleware, CacheService
        └── Features/{Auth,Books,Todos}/
```

---

## 2. High-Level System Diagram

```mermaid
flowchart LR
    Client["HTTP Client / Frontend\n(localhost:5173)"] --> Pipeline["ASP.NET Core 10 Pipeline\nCorrelation -> WideEvent -> CORS -> RateLimiter -> Auth"]
    Pipeline --> Health["HealthController\n/health/{live,ready,startup,dependencies}"]
    Pipeline --> Auth["Features/Auth\nAuthController -> AuthService"]
    Pipeline --> Books["Features/Books\nBookController -> BookService"]
    Pipeline --> Todos["Features/Todos\nTodoController -> TodoService"]

    Auth --> DbCtx["AppDbContext\n(EF Core + Dapper)"]
    Books --> DbCtx
    Todos --> DbCtx
    Health --> DbCtx

    Auth --> Cache["CacheService\n(IFusionCache: L1 Memory + L2 Redis)"]
    Books --> Cache

    DbCtx --> PG[("PostgreSQL 17\nbookshelf DB")]
    Cache --> Redis[("Redis 7\nbookism:* prefix")]
    Health --> Redis

    Pipeline -.-> Serilog["Serilog CompactJsonFormatter\n(1 canonical event / request)"]
    Pipeline -.-> OTel["OpenTelemetry OTLP\n(optional via env var)"]
```

---

## 3. Core Components

### 3.1 Frontend / User Interface
Not present in this repository. CORS policy `"DefaultCors"` in `Program.cs` allows `http://localhost:5173` with credentials, indicating an external frontend is expected to consume this API.

### 3.2 Backend / Server / API (`src/Bookism.Api`)
- **Framework/Runtime**: ASP.NET Core 10 (`net10.0`).
- **Entry Point**: `src/Bookism.Api/Program.cs` registers Serilog, OpenTelemetry, `HttpClient` standard resilience handler, Redis + FusionCache, `AppDbContext`, feature services (`IAuthService`, `IBookService`, `ITodoService`), FluentValidation (`AddValidatorsFromAssemblyContaining<Program>()`), `JwtOptions` (`ValidateOnStart`), rate limiters, OpenAPI/Scalar (Development only), and middleware pipeline.
- **Controllers** (auto-discovered inside the single assembly):
  - `Features/Auth/Controllers/AuthController.cs` — `/api/auth/*` (`auth-policy` rate limit: 10 req/min).
  - `Features/Books/Controllers/BookController.cs` — `/api/books` (`public-policy` rate limit: 60 req/min; `GET` anonymous, mutations require `admin` role).
  - `Features/Todos/Controllers/TodoController.cs` — `/api/todos` (requires authentication, scoped by JWT `NameIdentifier`).
  - `Common/Health/HealthController.cs` — `/health/live`, `/health/ready`, `/health/startup`, `/health/dependencies` (`[AllowAnonymous]`).
- **Services**:
  - `AuthService` — registration, BCrypt login verification, JWT creation, session introspection.
  - `BookService` — Hybrid CQS: Dapper + `ICacheService` for reads (`GetAllAsync`, `GetByIdAsync`), EF Core for writes + cache eviction.
  - `TodoService` — user-scoped CRUD operations (ownership checked via `UserId`).
- **Background Jobs / Workers**: None present in the repository.

### 3.3 Shared / Common Infrastructure (`src/Bookism.Api/Common`)
- **DTO Envelopes (`Dto/ApiResponse.cs`)**: `ApiResponse<T>`, `ApiMeta`, `PagedData<T>`, `PaginationMeta`, `ApiErrorResponse`, `ApiErrorDetail`, `ValidationErrorDetail`, `HealthResponse`.
- **Middleware (`Middleware/`)**:
  - `CorrelationMiddleware` — reads or generates `X-Request-ID`, stores it in `HttpContext.Items["TraceId"]`, echoes it on response headers.
  - `WideEventMiddleware` — wraps request execution using `Stopwatch.GetTimestamp()` and emits exactly **one canonical JSON event** (`Bookism.Canonical`) in `finally` (`Information` for `< 500`, `Error` for `>= 500` or unhandled exception).
- **Logging Accumulator (`Logging/WideEventContext.cs`)**: Scoped `IWideEventContext` storing business dimensions (`SetBusiness`) and sanitized exception metadata (`SetError`).
- **Exception Filter (`Filters/ApiExceptionFilter.cs`)**: Catches unhandled exceptions, records them via `IWideEventContext.SetError`, and returns HTTP `500` with a sanitized `ApiErrorResponse`.
- **Caching (`Services/CacheService.cs`)**: `ICacheService` delegating `GetAsync`, `SetAsync`, and `RemoveAsync` to `IFusionCache` (L1 memory + L2 Redis with fail-safe), plus non-blocking prefix deletion on Redis (`RemoveByPrefixAsync`).
- **Telemetry Options (`Options/ServiceMetadataOptions.cs`)**: Holds `ServiceName`, `Version`, `Environment`, `CommitHash`, `Region`, `InstanceId`.

### 3.4 Data Layer (`src/Bookism.Api/Data`)
- `AppDbContext.cs` maps all entities to PostgreSQL `snake_case` tables (`users`, `authors`, `publishers`, `categories`, `formats`, `books`, `books_authors`, `books_categories`, `todos`) and applies a global soft-delete query filter on `Book` (`DeletedAt == null`).

---

## 4. Data Flow

```mermaid
sequenceDiagram
    participant C as Client
    participant Corr as CorrelationMiddleware
    participant Wide as WideEventMiddleware
    participant Ctrl as BookController
    participant Svc as BookService
    participant Cache as CacheService (FusionCache)
    participant DB as PostgreSQL (AppDbContext / Dapper)

    C->>Corr: GET /api/books?page=1&limit=10
    Corr->>Wide: Set TraceId (X-Request-ID)
    Wide->>Ctrl: Start Stopwatch & invoke next
    Ctrl->>Svc: GetAllAsync(page, limit, search, ct)
    Svc->>Cache: GetAsync("books:list:p1:l10:sall")
    alt Cache Hit
        Cache-->>Svc: BookListCacheEntry
        Svc->>Wide: SetBusiness("cache.hit", true)
    else Cache Miss / Redis Degraded
        Cache-->>Svc: null
        Svc->>Wide: SetBusiness("cache.hit", false)
        Svc->>DB: Dapper COUNT + SELECT SQL
        DB-->>Svc: Rows + totalCount
        Svc->>Cache: SetAsync(key, entry, TTL)
    end
    Svc-->>Ctrl: (Items, TotalCount)
    Ctrl-->>Wide: 200 OK ApiResponse<PagedData<BookDetailDto>>
    Wide-->>C: Response + X-Request-ID header
    Wide->>Wide: Emit 1 JSON Canonical Log Event (finally)
```

- **Validation Boundary**: FluentValidation auto-validation intercepts invalid DTOs before controller action bodies execute; `ApiBehaviorOptions.InvalidModelStateResponseFactory` formats failures as HTTP `422 Unprocessable Entity` using `ApiErrorResponse`.
- **Error Boundary**: Unhandled exceptions inside MVC actions are intercepted by `ApiExceptionFilter`, attached to `IWideEventContext`, and serialized as HTTP `500` without leaking stack traces.

---

## 5. Data Stores

| Store | Technology | Purpose | Main Tables / Keyspace | Schema / Lifecycle |
| :--- | :--- | :--- | :--- | :--- |
| Primary DB | PostgreSQL 17 (`postgres:17-alpine`) | Durable relational store (`bookshelf`) | `users`, `authors`, `publishers`, `categories`, `formats`, `books`, `books_authors`, `books_categories`, `todos` | Mapped in `AppDbContext` with `UseSnakeCaseNamingConvention()`. Migrations directory is not currently present in `src/Bookism.Api`; seed SQL is at `guides/seed_data.sql`. |
| Cache | Redis 7 (`redis:7-alpine`, `--appendonly yes`) | L2 distributed cache behind FusionCache L1 memory | Prefix `bookism:` (e.g., `books:*`, `books:list:*`) | TTL-based expiration with fail-safe fallback and prefix eviction on write mutations. |

---

## 6. External Integrations / APIs

- **PostgreSQL 17** via `Npgsql.EntityFrameworkCore.PostgreSQL` and `Dapper` (connection string `ConnectionStrings:DefaultConnection`).
- **Redis 7** via `StackExchange.Redis` and `Microsoft.Extensions.Caching.StackExchangeRedis` (connection string `ConnectionStrings:Redis`, `abortConnect=false`, `ConnectTimeout=3000`).
- **OTLP Collector (optional)** via `OpenTelemetry.Exporter.OpenTelemetryProtocol`; enabled only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **No third-party SaaS APIs, payment gateways, or email providers** are evident from the repository.

---

## 7. Key Technologies

- **Runtime**: .NET 10 (`net10.0`, SDK `10.0.405` pinned in `global.json`).
- **Data Access**: EF Core (`10.0.16`, `Npgsql` `10.0.4`, `EFCore.NamingConventions` `10.0.1`) + Dapper (`2.1.89`) for Hybrid CQS.
- **API Documentation**: `Microsoft.AspNetCore.OpenApi` (`10.*`) + `Scalar.AspNetCore` (`3.6.0`) — replaces Swashbuckle.
- **Caching**: `ZiggyCreatures.FusionCache` (`2.11.0`) + `SystemTextJson` serializer — adds L1 memory, fail-safe mode, and stampede protection on top of Redis.
- **Resilience**: `Microsoft.Extensions.Http.Resilience` (`11.1.0`) — standard resilience handler for outgoing `HttpClient` (uses Polly v8 transitively).
- **Observability**: `Serilog.AspNetCore` (`10.*`) + `Serilog.Formatting.Compact` (`3.1.0`) + `OpenTelemetry.*` (`1.22.0`).
- **Validation & Security**: `FluentValidation.AspNetCore` (`11.3.1`), `BCrypt.Net-Next` (`4.2.0`), `Microsoft.AspNetCore.Authentication.JwtBearer` (`10.0.16`).
- **Testing**: `xUnit` (`2.5.3`), `Moq` (`4.21.0`), `Shouldly` (`4.3.0`, BSD license), `Microsoft.EntityFrameworkCore.InMemory` (`10.0.16`), `coverlet.collector` (`6.0.0`).

---

## 8. Deployment & Infrastructure

- **Containerization**: Multi-stage `Dockerfile` (`sdk:10.0-alpine` for `build` and `migrator`, `aspnet:10.0-alpine` for `final`). Runs as non-root user `app`, exposes port `8080`, installs `curl` for `HEALTHCHECK` against `/health/ready`.
- **Local Orchestration**: `docker-compose.yml` starts `postgres`, `redis`, ephemeral `migration` (`dotnet-ef database update`), and `api` (`5164:8080`) on bridge network `bookism_network`.
- **CI/CD**: `.github/workflows/ci.yml` runs on `push`/`pull_request` to `main`/`master` with two jobs:
  1. `build-and-test`: .NET 10 restore, Release build, `dotnet test bookism.sln` with OpenCover/Cobertura coverage upload.
  2. `docker-validation`: Builds `final` and `migrator` Docker targets.
- **Production Hosting Target**: Not evident from the repository (Kubernetes manifests/Helm charts are not present).

---

## 9. Security Architecture

- **Authentication**: JWT Bearer tokens validated with issuer, audience, lifetime, and HS256 symmetric signing key (`JwtOptions` validated via `ValidateDataAnnotations().ValidateOnStart()`). Token is extracted from the `jwt` `HttpOnly` cookie (`SameSite=Lax`, `Secure=true`, 2-hour expiry).
- **Password Storage**: BCrypt hashing via `BCrypt.Net-Next`.
- **Authorization**: `[Authorize(Roles = "admin")]` guards mutating catalog endpoints; `[Authorize]` + `UserId` claim filtering guards user-scoped todo endpoints (BOLA/IDOR mitigation).
- **Rate Limiting**: Fixed-window policies (`auth-policy`: 10 req/min, `public-policy`: 60 req/min) returning HTTP `429` with `Retry-After` header and standardized error envelope.
- **Input Validation & Error Sanitization**: FluentValidation returns `422`; `ApiExceptionFilter` hides stack traces on `500`.
- **CORS**: `DefaultCors` allows `http://localhost:5173` with credentials.
- **Secrets Management**: Template in `.env.example`; placeholder key in `appsettings.json` is overridden via environment variables (`JWT_KEY`, `JWT_ISSUER`, `JWT_AUDIENCE`, `Jwt__Key`). Do not commit real `.env` secrets.

---

## 10. Monitoring & Observability

- **Structured Logging**: Serilog with `CompactJsonFormatter` configured in `Program.cs` and `appsettings.json` (`Default: Warning`, `Bookism.Canonical: Information`).
- **Canonical Wide Events**: `WideEventMiddleware` emits one context-rich JSON event per HTTP request containing `request_id`, `method`, `path`, `status_code`, `outcome`, `duration_ms`, `client_ip`, `service` metadata, `user` claims, `business` dictionary, and `error`.
- **Distributed Tracing & Metrics**: OpenTelemetry instruments ASP.NET Core and `HttpClient` and exports over OTLP when `OTEL_EXPORTER_OTLP_ENDPOINT` is configured.
- **Health Probes**:
  - `/health/live` — process liveness only (never checks external dependencies).
  - `/health/ready` — returns `200 UP` (DB + Redis up), `206 DEGRADED` (DB up, Redis down), or `503 DOWN` (DB down).
  - `/health/startup` — startup warm-up confirmation.
  - `/health/dependencies` — detailed dependency status.

---

## 11. Performance & Scalability

- **Hybrid CQS**: Dapper handles read-heavy catalog queries without EF Core change-tracking overhead; EF Core handles writes and relational mappings.
- **Two-Level Caching**: `FusionCache` serves hot reads from L1 memory backed by L2 Redis with stampede protection and fail-safe stale reads during transient outages.
- **Pagination**: Collection endpoints enforce bounded pagination (`page >= 1`, `limit` clamped in service layer).
- **Known Limitations**:
  - `CacheService.RemoveByPrefixAsync` calls `server.Keys(pattern: prefix + "*")` on `endpoints[0]`, which can be slow on very large Redis keyspaces or clustered Redis topologies.
  - L1 memory caches across multiple API replicas are not synchronized via a Redis backplane yet.

---

## 12. Development Workflow

- **Prerequisites**: .NET 10 SDK (`10.0.405`), Docker + Docker Compose.
- **Commands**:
  - Start dependencies: `docker compose up -d postgres redis`
  - Seed data: `PGPASSWORD=postgres psql -h localhost -p 5432 -U postgres -d bookshelf -f guides/seed_data.sql`
  - Restore & run: `dotnet restore bookism.sln && dotnet run --project src/Bookism.Api`
  - Build Release: `dotnet build bookism.sln -c Release`
  - Run tests: `dotnet test bookism.sln -c Release`
  - Filter tests: `dotnet test bookism.sln --filter "FullyQualifiedName~Features.Books"`

---

## 13. Testing Strategy

- **Single Test Project**: `tests/Bookism.Tests/Bookism.Tests.csproj` (`xUnit` + `Moq` + `Shouldly` + `EF Core InMemory`).
- **Scope**: Unit tests covering `Common/` (`HealthControllerTests`, `ApiExceptionFilterTests`, `CorrelationMiddlewareTests`, `WideEventMiddlewareTests`, `CacheServiceTests`) and `Features/` (controllers, services, validators for `Auth`, `Books`, `Todos`).
- **Current Result**: 63 passing tests, 0 failures, 0 build warnings.
- **Gaps**: No end-to-end integration tests using `WebApplicationFactory` + `Testcontainers` (PostgreSQL/Redis) are implemented yet; Dapper raw SQL paths are bypassed when running against EF Core InMemory.

---

## 14. Architectural Decisions & Rationale

| Decision | Evidence | Rationale & Consequences |
| :--- | :--- | :--- |
| 2-project Vertical Slice (`Bookism.Api` + `Bookism.Tests`) | `bookism.sln`, `src/Bookism.Api/Features/` | Replaced an 11-project Modular Monolith to eliminate multi-assembly ceremony (`*ModuleExtensions`, `AddApplicationPart`, 3 `DbContext`s) for a personal project while keeping domain colocation. Tradeoff: compiler no longer enforces hard assembly boundaries between features. |
| Single `AppDbContext` | `src/Bookism.Api/Data/AppDbContext.cs` | Simplifies DI and migrations while preserving identical `snake_case` PostgreSQL table names. |
| Canonical Wide-Event Logging with Serilog | `WideEventMiddleware.cs`, `Program.cs` | Consolidates per-request diagnostics and business context into one queryable JSON line instead of scattered log messages. |
| OpenAPI + Scalar over Swashbuckle | `Bookism.Api.csproj`, `Program.cs` | Aligns with .NET 10 built-in OpenAPI generator and modern interactive UI. |
| Shouldly over FluentAssertions v8 | `Bookism.Tests.csproj` | Avoids FluentAssertions v8 commercial licensing in favor of BSD-licensed `Shouldly`. |
| `Microsoft.Extensions.Http.Resilience` over direct Polly | `Bookism.Api.csproj`, `Program.cs` | Uses Polly v8 transitively without Polly's direct OSMF fee. |

---

## 15. Constraints, Risks, and Technical Debt

- **Missing EF Core `Migrations/` folder**: `docker-compose.yml` defines a `migration` service running `dotnet-ef database update`, but no `Migrations/` folder is currently committed under `src/Bookism.Api/`. Fresh environments rely on `guides/seed_data.sql` or creating an initial migration.
- **No Redis Backplane for `FusionCache`**: When scaling beyond 1 replica, L1 memory entries remain local until expiration.
- **Prefix Eviction on `endpoints[0]`**: `CacheService.RemoveByPrefixAsync` assumes a single-endpoint Redis server; Redis Cluster would require scanning all master nodes or switching to FusionCache tagging.
- **Default JWT Placeholder in `appsettings.json`**: Safe only for local dev; production must inject `JWT_KEY` via environment/secret store.
- **Minor Comment Drift**: `docker-compose.yml` line 67 still reads `ASP.NET Core 8 Web API` in a comment.

---

## 16. Future Considerations / Roadmap

### Explicitly Documented Future Work (`guides/`)
- Adding background workers via `System.Threading.Channels` + `BackgroundService` (`guides/cheatsheet-background-and-observability.md`).
- Adding ASP.NET Core `OutputCache` with tag-based eviction on public catalog endpoints.
- Adding `WebApplicationFactory` + `Testcontainers` integration tests (`guides/cheatsheet-testing.md`).
- Reference vertical-slice guide for adding a `Reviews` feature (`guides/guide-full-feature-book-reviews.md`).

### Architectural Opportunities (Not Yet Implemented)
- Replacing Redis `Keys(prefix + "*")` eviction with FusionCache tags / backplane for multi-replica cache coherence.
- Adding an initial EF Core migration matching the `bookshelf` schema so the Docker `migration` runner applies schema cleanly on empty databases.
