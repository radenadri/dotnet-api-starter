# Unit, Architecture & Integration Testing Cheatsheet

Panduan pengujian otomatis pada `Bookism` (.NET 10) menggunakan **xUnit**, **Moq**, **FluentAssertions**, **Coverlet**, serta strategi *Architecture Boundary Tests* dan *Integration Testing*.

---

## 1. Menjalankan Test & Mengukur Code Coverage

```bash
export PATH="/usr/local/share/dotnet:$PATH"
cd /Users/macbook/Documents/Work/KAI/sandbox/bookism

# 1. Jalankan seluruh unit & architecture tests (6 test projects)
dotnet test bookism.sln

# 2. Jalankan test untuk satu domain modul saja
dotnet test tests/Modules/Bookism.Modules.Identity.Tests/Bookism.Modules.Identity.Tests.csproj

# 3. Filter test spesifik (misal ModuleBoundaryTests)
dotnet test bookism.sln --filter "FullyQualifiedName~ModuleBoundaryTests"

# 4. Kumpulkan Code Coverage (OpenCover) untuk SonarQube (>= 70%)
dotnet test bookism.sln --collect:"XPlat Code Coverage" -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=opencover
```

---

## 2. Guard `IsRelational()` untuk EF Core InMemory

`Microsoft.EntityFrameworkCore.InMemory` tidak mendukung SQL mentah (Dapper) atau bulk relational operations (`.ExecuteUpdateAsync()`, `.ExecuteDeleteAsync()`).

Gunakan guard `_db.Database.IsRelational()` pada service yang menggabungkan Dapper + EF Core:

```csharp
if (_db.Database.IsRelational())
{
    var connection = _db.Database.GetDbConnection();
    profile = await connection.QueryFirstOrDefaultAsync<UserProfileDto>(...);
}
else
{
    // Fallback EF Core LINQ saat dijalankan dengan UseInMemoryDatabase di Unit Test
    var u = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
    if (u != null)
        profile = new UserProfileDto(u.Id, u.Username, u.Email, u.Role, u.IsActive, u.CreatedAt);
}
```

---

## 3. Architecture Boundary Tests (`ModuleBoundaryTests`)

Dalam Modular Monolith, kita mengunci agar modul tidak saling bergantung secara tidak sengaja menggunakan refleksi assembly di `tests/Bookism.Architecture.Tests/ModuleBoundaryTests.cs`:

```csharp
[Fact]
public void CatalogModule_ShouldNotReference_IdentityOrTodos()
{
    var referenced = typeof(CatalogModuleExtensions).Assembly
        .GetReferencedAssemblies()
        .Select(a => a.Name)
        .ToList();

    referenced.Should().NotContain(typeof(IdentityModuleExtensions).Assembly.GetName().Name);
    referenced.Should().NotContain(typeof(TodosModuleExtensions).Assembly.GetName().Name);
}
```

---

## 4. Blueprint Integration Testing (`WebApplicationFactory` + `Testcontainers`)

Untuk menguji pipeline HTTP end-to-end (Middleware, FluentValidation, Rate Limiter, Dapper SQL asli di PostgreSQL, dan Redis):

1. Tambahkan `public partial class Program { }` di akhir `src/Bookism.Api/Program.cs` (atau `<InternalsVisibleTo Include="bookism.Tests" />` di `Bookism.Api.csproj`).
2. Gunakan `Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory<Program>`) + `Testcontainers.PostgreSql` + `Testcontainers.Redis`:
   ```csharp
   public class CustomWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
   {
       private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build();
       private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();

       public async Task InitializeAsync()
       {
           await Task.WhenAll(_pg.StartAsync(), _redis.StartAsync());
       }

       protected override void ConfigureWebHost(IWebHostBuilder builder)
       {
           builder.UseSetting("ConnectionStrings:DefaultConnection", _pg.GetConnectionString());
           builder.UseSetting("ConnectionStrings:Redis", _redis.GetConnectionString());
       }

       public new async Task DisposeAsync()
       {
           await Task.WhenAll(_pg.DisposeAsync().AsTask(), _redis.DisposeAsync().AsTask());
       }
   }
   ```
