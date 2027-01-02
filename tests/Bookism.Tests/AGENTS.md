# Bookism.Tests

## Package Identity
Single xUnit test project covering `Bookism.Api.Common` and `Bookism.Api.Features` using **xUnit**, **Moq**, **Shouldly** (BSD-licensed), and **EF Core InMemory**.

## Setup & Run
```bash
dotnet test tests/Bookism.Tests/Bookism.Tests.csproj -c Release
dotnet test tests/Bookism.Tests/Bookism.Tests.csproj --filter "FullyQualifiedName~WideEventMiddlewareTests"
dotnet test tests/Bookism.Tests/Bookism.Tests.csproj --collect:"XPlat Code Coverage"
```

## Patterns & Conventions
- **Folder Mirroring**:
  - Cross-cutting tests: `Common/` (`HealthControllerTests.cs`, `Filters/`, `Middleware/`, `Services/`).
  - Feature tests: `Features/{Auth,Books,Todos}/{Controllers,Services,Validators}/`.
- **Assertions**:
  - DO: Use **Shouldly** (`result.ShouldNotBeNull()`, `result.ShouldBe(42)`, `await Should.ThrowAsync<T>(act)`).
  - DON'T: Re-introduce `FluentAssertions` v8 (commercial license / D-Tier).
- **Options Namespace Collision**: In middleware tests importing `Bookism.Api.Common.Options`, qualify `Microsoft.Extensions.Options.Options.Create(...)`.
- **Database Fakes**: Use `AppDbContext` with `UseInMemoryDatabase(Guid.NewGuid().ToString())` — see `Common/HealthControllerTests.cs` and `Features/Books/Services/BookServiceTests.cs`.
- **Keep `Microsoft.EntityFrameworkCore.InMemory` on `10.0.16`** to match `Bookism.Api`'s EF Core version.

## Key Files
- Wide-event tests: `Common/Middleware/WideEventMiddlewareTests.cs`
- FusionCache tests: `Common/Services/CacheServiceTests.cs`
- Health probe tests: `Common/HealthControllerTests.cs`
- Book service tests: `Features/Books/Services/BookServiceTests.cs`

## JIT Index Hints
- List all test files: `find tests/Bookism.Tests -name "*Tests.cs" | sort`
- Filter by feature: `dotnet test bookism.sln --filter "FullyQualifiedName~Features.Auth"`

## Pre-PR Check
```bash
dotnet build bookism.sln -c Release && dotnet test bookism.sln -c Release --no-build
```
