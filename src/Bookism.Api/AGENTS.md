# Bookism.Api

## Package Identity
Single ASP.NET Core 10 (`net10.0`) Web API project hosting all vertical-slice features (`Auth`, `Books`, `Todos`), shared infrastructure (`Common/`), and `AppDbContext` (`Data/`).

## Setup & Run
```bash
docker compose up -d postgres redis
dotnet restore src/Bookism.Api/Bookism.Api.csproj
dotnet run --project src/Bookism.Api
# Dev API docs: /openapi/v1.json and /scalar/v1
```

## Patterns & Conventions
- **Vertical Slice Layout**: Put feature code inside `Features/<Feature>/{Controllers,Dto,Models,Services,Validators}`.
- **Hybrid CQS**: Use Dapper for heavy reads and EF Core (`AppDbContext`) for writes — see `Features/Books/Services/BookService.cs`.
- **Caching**: Inject `ICacheService` (backed by `IFusionCache` L1 memory + L2 Redis) — see `Common/Services/CacheService.cs`.
- **Logging (Wide Events)**:
  - DO: Inject scoped `IWideEventContext` and call `SetBusiness(key, value)` in services (e.g., `Features/Books/Services/BookService.cs`).
  - DON'T: Inject `IWideEventContext` (Scoped) into `CacheService` (Singleton) — causes captive dependency.
  - DON'T: Scatter `ILogger.LogInformation(...)` calls inside request handlers.
- **Validation**: Inherit `AbstractValidator<TDto>` — auto-discovered by `AddValidatorsFromAssemblyContaining<Program>()` in `Program.cs`.
- **Health Probes**: Keep `/health/live` free of external dependency checks (`Common/Health/HealthController.cs`).
- **Keep `Serilog.AspNetCore` on `10.*`** to match `net10.0` and avoid `System.Text.Json 11.0.0` `NU1903` advisories.
- **Keep `Microsoft.EntityFrameworkCore.Relational` pinned to `10.0.16`** to avoid `MSB3277` conflicts with `Bookism.Tests`.

## Key Files
- Composition root: `Program.cs`
- EF Core DbContext: `Data/AppDbContext.cs`
- Envelopes: `Common/Dto/ApiResponse.cs`
- Wide-event middleware: `Common/Middleware/WideEventMiddleware.cs`
- Exception filter: `Common/Filters/ApiExceptionFilter.cs`
- Hybrid cache: `Common/Services/CacheService.cs`
- Health probes: `Common/Health/HealthController.cs`
- JWT fail-fast options: `Features/Auth/Options/JwtOptions.cs`

## JIT Index Hints
- Find DI registrations: `grep -n "AddScoped\|AddSingleton\|AddDbContext" src/Bookism.Api/Program.cs`
- Find DB mappings: `grep -n "ToTable(" src/Bookism.Api/Data/AppDbContext.cs`
- Find wide-event fields: `grep -rn "SetBusiness\|SetError" src/Bookism.Api`

## Pre-PR Check
```bash
dotnet build src/Bookism.Api/Bookism.Api.csproj -c Release && dotnet test bookism.sln -c Release
```
