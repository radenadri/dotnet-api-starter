# Caching, JWT Security & Rate Limiting Cheatsheet

Panduan pola **Distributed Cache-Aside (Redis 7)**, **Fail-Fast JWT Options Validation**, **HttpOnly Cookie Authentication**, dan **Native .NET Rate Limiting** pada `Bookism` (.NET 10).

---

## 1. Distributed Cache-Aside dengan Graceful Degradation (`ICacheService`)

Pada `src/Bookism.Api/Common/Services/CacheService.cs`, semua operasi Redis dibungkus dalam `try/catch` yang mencatat `LogWarning` alih-alih melempar exception. Jika Redis mati, aplikasi tetap berjalan mulus membaca langsung dari PostgreSQL.

### Pola Penggunaan di Service (`BookService`)
```csharp
var cacheKey = $"books:{id}";

// 1. Cek Redis Cache terlebih dahulu
var cached = await _cache.GetAsync<BookDetailDto>(cacheKey, ct);
if (cached is not null)
    return cached;

// 2. Cache Miss -> Query PostgreSQL via Dapper
var book = await QueryBookFromDbAsync(id, ct);
if (book is not null)
{
    // 3. Simpan ke Redis (15m absolute, 5m sliding)
    await _cache.SetAsync(cacheKey, book, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(5), ct);
}

return book;
```

### Invalidation Berbasis Prefix saat Mutasi
Saat `CreateAsync`, `UpdateAsync`, atau `DeleteAsync` berhasil:
```csharp
await _cache.RemoveAsync($"books:{id}", ct);
await _cache.RemoveByPrefixAsync("books:list:", ct);
```

---

## 2. Fail-Fast JWT Options (`IOptions<JwtOptions>` + `ValidateOnStart`)

Jangan pernah membaca `builder.Configuration["Jwt:Key"]!` secara *lazy* di dalam lambda `AddJwtBearer`. Jika konfigurasi hilang di mode `Production`, aplikasi akan menyala diam-diam lalu crash (`ArgumentNullException`) saat request pertama masuk.

Gunakan **Options Pattern + DataAnnotations + `ValidateOnStart()`**:

```csharp
// src/Bookism.Api/Features/Auth/Options/JwtOptions.cs
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required(ErrorMessage = "Jwt:Key (or JWT_KEY) is required.")]
    [MinLength(32, ErrorMessage = "Jwt:Key must be at least 32 characters for HS256.")]
    public string Key { get; set; } = string.Empty;

    [Required] public string Issuer { get; set; } = string.Empty;
    [Required] public string Audience { get; set; } = string.Empty;
}
```

### Fallback Environment Variable Datar (`JWT_KEY`)
Di `IdentityModuleExtensions.cs`, gunakan `PostConfigure` sebelum `ValidateDataAnnotations().ValidateOnStart()` agar mendukung file `.env` (`JWT_KEY`) maupun `appsettings` (`Jwt:Key`):

```csharp
services.AddOptions<JwtOptions>()
    .Bind(configuration.GetSection(JwtOptions.SectionName))
    .PostConfigure(opt =>
    {
        if (string.IsNullOrWhiteSpace(opt.Key))
            opt.Key = configuration["JWT_KEY"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(opt.Issuer))
            opt.Issuer = configuration["JWT_ISSUER"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(opt.Audience))
            opt.Audience = configuration["JWT_AUDIENCE"] ?? string.Empty;
    })
    .ValidateDataAnnotations()
    .ValidateOnStart();
```

---

## 3. Dual-Transport Auth & HttpOnly Cookie

- **Cookie Extraction**: `JwtBearerEvents.OnMessageReceived` membaca cookie `"jwt"` jika header `Authorization: Bearer ...` tidak dikirim.
- **Cookie Security Flags**:
  - `HttpOnly = true`: Mencegah akses JavaScript (`document.cookie`) terhadap token (mitigasi XSS).
  - `Secure = true`: Hanya dikirim lewat HTTPS (atau `localhost` di browser modern).
  - `SameSite = SameSiteMode.Lax`: Perlindungan CSRF dasar untuk navigasi standar.

---

## 4. Native Rate Limiting (`Microsoft.AspNetCore.RateLimiting`)

Dikonfigurasi di `src/Bookism.Api/Program.cs` dengan dua policy:
- **`auth-policy`**: `10 req/menit` (`QueueLimit = 0`) pada `AuthController` untuk menahan *brute-force* dan *credential stuffing*.
- **`public-policy`**: `60 req/menit` (`QueueLimit = 5`) pada `BookController`.
- **OnRejected**: Mengembalikan HTTP `429 Too Many Requests`, header `Retry-After` (RFC 6585), dan `ApiErrorResponse` standar lengkap dengan `TraceId`.
