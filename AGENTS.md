# Bookism

## Project Snapshot
ASP.NET Core 10 (`net10.0`) RESTful Web API using a **2-project Vertical Slice (`Features/`)** structure (`src/Bookism.Api` + `tests/Bookism.Tests`), PostgreSQL 17 (EF Core + Dapper), Redis 7 (`FusionCache`), `Serilog` canonical wide-event logging, `OpenTelemetry`, `Microsoft.Extensions.Http.Resilience`, and `OpenAPI + Scalar`.

## Root Setup Commands
```bash
dotnet restore bookism.sln
dotnet build bookism.sln -c Release
dotnet test bookism.sln -c Release
dotnet run --project src/Bookism.Api
```

## Universal Conventions
- Keep the solution at **2 `.csproj` files** unless explicitly asked to split assemblies.
- Follow **Vertical Slice** colocation under `src/Bookism.Api/Features/<Feature>/`.
- Use **one canonical wide event per request** via `IWideEventContext.SetBusiness(...)` instead of scattered `ILogger.LogInformation` calls.
- Return standardized envelopes (`ApiResponse<T>`, `PagedData<T>`, `ApiErrorResponse`) from `Bookism.Api.Common.Dto`.
- Use **Shouldly** (not FluentAssertions) for assertions in `tests/Bookism.Tests`.
- Commit format: Conventional Commits (`feat(...)`, `fix(...)`, `refactor(...)`, `docs(...)`, `chore(...)`).

## Security & Secrets
- Never commit `.env` files, real JWT keys, or database passwords.
- Use `.env.example` as the template for environment variables (`JWT_KEY`, `JWT_ISSUER`, `JWT_AUDIENCE`).
- Protect mutating catalog routes with `[Authorize(Roles = "admin")]` and scope user resources by `ClaimTypes.NameIdentifier`.

## JIT Index
### Project Structure
- Web API (`src/Bookism.Api/`): [src/Bookism.Api/AGENTS.md](src/Bookism.Api/AGENTS.md)
- Unit Tests (`tests/Bookism.Tests/`): [tests/Bookism.Tests/AGENTS.md](tests/Bookism.Tests/AGENTS.md)
- Architecture overview: [ARCHITECTURE.md](ARCHITECTURE.md)
- Engineering guides: [guides/README.md](guides/README.md)

### Quick Find Commands
- Find controllers: `find src/Bookism.Api -name "*Controller.cs"`
- Find services: `find src/Bookism.Api -name "*Service.cs"`
- Find validators: `find src/Bookism.Api -name "*Validator.cs"`
- Search routes: `grep -rn "\[Route(" src/Bookism.Api`
- Run single test class: `dotnet test bookism.sln --filter "FullyQualifiedName~BookServiceTests"`

## Definition of Done
- `dotnet build bookism.sln -c Release` succeeds with **0 errors and 0 warnings**.
- `dotnet test bookism.sln -c Release --no-build` passes completely.
- Documentation (`README.md`, `guides/`, `ARCHITECTURE.md`) stays aligned when structure or packages change.
