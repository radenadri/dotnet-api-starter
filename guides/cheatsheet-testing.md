# Unit & Integration Testing Cheatsheet

Panduan pengujian otomatis pada `Bookism` (.NET 10) menggunakan **xUnit**, **Moq**, **Shouldly**, **Coverlet**, serta strategi *Integration Testing* di satu project test tunggal (`tests/Bookism.Tests`).

---

## 1. Menjalankan Test & Mengukur Code Coverage

```bash
export PATH="/usr/local/share/dotnet:$PATH"
cd /Users/macbook/Documents/Work/KAI/sandbox/bookism

# 1. Jalankan seluruh unit tests (Bookism.Tests)
dotnet test bookism.sln

# 2. Jalankan test untuk satu fitur saja (misal Features.Auth)
dotnet test bookism.sln --filter "FullyQualifiedName~Features.Auth"

# 3. Kumpulkan Code Coverage (OpenCover) untuk SonarQube (>= 70%)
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

## 3. Struktur Folder `tests/Bookism.Tests`

Seluruh unit test dikelompokkan mengikuti struktur `src/Bookism.Api/`:
- `tests/Bookism.Tests/Common/` — `HealthControllerTests`, `ApiExceptionFilterTests`, `CorrelationMiddlewareTests`, `WideEventMiddlewareTests`, `CacheServiceTests`.
- `tests/Bookism.Tests/Features/Auth/` — controller, service, dan validator tests untuk Auth.
- `tests/Bookism.Tests/Features/Books/` — controller, service, dan validator tests untuk Books.
- `tests/Bookism.Tests/Features/Todos/` — controller, service, dan validator tests untuk Todos.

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
