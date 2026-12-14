# ADR-0001: Multi-Project Modular Monolith Boundaries

- **Status**: Accepted
- **Date**: 2026-12-14

## Context

`bookism` began as a single-project technical-layer monolith (`Controllers/`, `Services/`, `Models/`, `Data/`). As the codebase grows along the learning roadmap, technical-layer coupling allows cross-domain shortcuts (such as `TodoItem.User` navigation properties across `Todos` and `Identity`) and makes module boundaries unenforceable by the compiler.

## Decision

Restructure `bookism` into a **multi-project assembly-enforced Modular Monolith**:
- `src/Bookism.Shared`: Cross-cutting envelopes (`ApiResponse<T>`, `ApiErrorResponse`), correlation middleware, global exception filter, and distributed cache abstraction (`ICacheService`).
- `src/Modules/Bookism.Modules.Identity`: Owns `IdentityDbContext`, `User`, `AuthController`, `AuthService`, and `JwtOptions`.
- `src/Modules/Bookism.Modules.Catalog`: Owns `CatalogDbContext`, `Book` aggregate entities, `BookController`, and `BookService`.
- `src/Modules/Bookism.Modules.Todos`: Owns `TodosDbContext`, `TodoItem`, `TodoController`, and `TodoService`.
- `src/Bookism.Api`: Composition root (`Program.cs`), `HealthController`, and HTTP pipeline configuration.

All module `DbContext`s connect to the existing PostgreSQL `bookshelf` database (`public` schema) with unchanged `snake_case` table names, removing cross-module EF Core navigation properties (`TodoItem.User`).

## Alternatives Considered

1. **Single-assembly folder vertical slices**: Simpler `.csproj` layout, but module boundaries are only convention-based and easily bypassed by `using` statements.
2. **Separate PostgreSQL schemas (`identity`, `catalog`, `todos`)**: Stronger physical DB isolation, but requires destructive/complex table migration from existing `public` schema tables.

## Consequences

- **Positive**: Compiler-enforced module isolation (`internal` types), independent `DbContext` per bounded context, zero-downtime compatibility with existing PostgreSQL tables, and clear microservice extraction seams.
- **Negative**: Slightly higher solution structure overhead (5 projects instead of 1) and explicit `AddApplicationPart` controller discovery in `Bookism.Api`.
