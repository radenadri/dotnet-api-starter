# Tutorial: Production Wide-Event Logging (Canonical Log Lines) & Engineering Guide

- **Module**: `observability`
- **Target Files**:
  - `src/Bookism.Shared/Options/ServiceMetadataOptions.cs`
  - `src/Bookism.Shared/Logging/WideEventContext.cs`
  - `src/Bookism.Shared/Middleware/WideEventMiddleware.cs`
  - `src/Bookism.Shared/Filters/ApiExceptionFilter.cs`
  - `src/Bookism.Api/Program.cs`
  - `src/Bookism.Api/appsettings.json`
  - `src/Modules/Bookism.Modules.Catalog/Services/BookService.cs`
  - `guides/cheatsheet-logging.md`
  - `guides/README.md`
  - `tests/Bookism.Shared.Tests/Middleware/WideEventMiddlewareTests.cs`
- **Estimated Effort**: 35 minutes / 9 steps
- **Prerequisites**: None

---

## 1. Problem & Context

Saat ini `Bookism` masih menggunakan konfigurasi logging bawaan ASP.NET Core di `appsettings.json`:
1. Output console masih berupa *unstructured text* (bukan JSON terstruktur yang mudah di-query oleh log aggregator seperti Loki, Datadog, atau CloudWatch).
2. Log tersebar di beberapa tempat (`ApiExceptionFilter`, `CacheService`, dan log HTTP internal `Microsoft.AspNetCore`), sehingga satu HTTP request bisa menghasilkan banyak baris log terpisah tanpa konteks bisnis yang menyatu.
3. Belum ada *environment characteristics* (service version, commit hash, region, instance ID) dan *business context* (`user.id`, `user.role`, `book.id`, `cache.hit`) di dalam satu event kanonik.
4. Panduan di `guides/` belum memiliki cheatsheet khusus mengenai standar *Wide Events* untuk production.

---

## 2. Root Cause & Technical Explanation

Pada aplikasi web tradisional, developer sering menyebar `ILogger.LogInformation(...)` di controller, service, dan repository. Dalam trafik production:
- **Log Fragmentation**: 1 request menghasilkan 5–15 baris log terpisah. Saat terjadi error, engineer harus melakukan korelasi manual antar baris menggunakan `TraceId`.
- **Missing "Unknown Unknowns"**: Log pesan statis seperti `"Book fetched"` tidak menyimpan dimensi bisnis (`cache_hit`, `user_role`, `page_size`, `book_id`) sehingga pertanyaan investigasi baru tidak bisa dijawab dari log historis.
- **Framework Noise**: Tanpa pembatasan `Microsoft.AspNetCore` di `appsettings.json`, Kestrel/Routing/MVC memancarkan log duplikat per request.

Solusinya adalah pola **Wide Events (Canonical Log Lines)**: memancarkan **tepat satu event JSON kaya konteks per HTTP request** di dalam blok `finally` pada middleware, sementara layer aplikasi hanya memperkaya (*enrich*) konteks bisnis ke objek scoped `IWideEventContext`.

---

## 3. Architecture & Design Decisions

- **Single Canonical Middleware (`WideEventMiddleware`)**: Mengukur durasi dengan `Stopwatch.GetTimestamp()` (zero-allocation), mengekstrak `TraceId` dari `CorrelationMiddleware`, klaim user (`NameIdentifier`, `Role`), metadata environment, serta hasil dari `IWideEventContext`, lalu memancarkan **1 JSON log** di blok `finally`.
- **Two Log Levels Only**:
  - `LogError` jika `statusCode >= 500` atau terjadi unhandled exception.
  - `LogInformation` untuk kondisi lainnya (`< 500`).
- **Native `AddJsonConsole` vs Third-Party Sink**: Menggunakan `Microsoft.Extensions.Logging.Console` (`AddJsonConsole`) bawaan .NET 10 agar tidak menambah dependensi eksternal baru, tetap menghasilkan JSON murni per baris (*newline-delimited JSON*) yang kompatibel dengan Docker/Kubernetes log collector.
- **DI Lifetime Safety**: `IWideEventContext` didaftarkan sebagai `Scoped` (1 per HTTP request). `CacheService` berstatus `Singleton`, sehingga **tidak boleh** meng-inject `IWideEventContext` secara langsung (menghindari *captive dependency*). Enrichments bisnis dilakukan oleh scoped services (`BookService`, `AuthService`, `TodoService`) atau controller.

```text
HTTP Request
  └─▶ CorrelationMiddleware (sets X-Request-ID / TraceId)
        └─▶ WideEventMiddleware (starts timer, enters try/finally)
              └─▶ Auth / RateLimiter / Controller / Service
                    └─▶ Enriches IWideEventContext (book.id, cache.hit, error, etc.)
              └─▶ finally: emits 1 JSON Canonical Log Line (Info or Error)
```

---

## 4. Step-by-Step Implementation Guide

> **Note on Code Placement**: Setiap langkah menyertakan **Search Anchor** dan **Context Lines** agar Anda dapat menempatkan kode dengan akurat.

---

### Step 1: Buat `ServiceMetadataOptions` untuk Environment Characteristics
- **Target File**: `src/Bookism.Shared/Options/ServiceMetadataOptions.cs`
- **Action**: Create New File
- **Semantic Scope**: Full class implementation

#### Complete Code
```csharp
namespace Bookism.Shared.Options;

/// <summary>
/// Holds immutable deployment and environment metadata attached to every canonical wide event.
/// Enables correlating production anomalies with specific releases, commits, or replicas.
/// </summary>
public sealed class ServiceMetadataOptions
{
    public const string SectionName = "ServiceMetadata";

    public string ServiceName { get; set; } = "bookism";
    public string Version { get; set; } = "1.0.0";
    public string Environment { get; set; } = "Development";
    public string CommitHash { get; set; } = "unknown";
    public string Region { get; set; } = "local";
    public string InstanceId { get; set; } = System.Environment.MachineName;
}
```

#### Why This Works
Menyimpan karakteristik environment di satu options class memungkinkan setiap wide event membawa `service.version`, `commitHash`, `region`, dan `instanceId` tanpa membaca `IConfiguration` berulang kali per request.

#### Micro-Check (Fast Feedback)
```bash
dotnet build src/Bookism.Shared/Bookism.Shared.csproj --no-restore
```
*Expected: Build succeeded dengan 0 error.*

---

### Step 2: Buat `IWideEventContext` (Scoped Accumulator per Request)
- **Target File**: `src/Bookism.Shared/Logging/WideEventContext.cs`
- **Action**: Create New File
- **Semantic Scope**: Interface & implementation

#### Complete Code
```csharp
namespace Bookism.Shared.Logging;

/// <summary>
/// Per-request accumulator for high-cardinality business context and error metadata.
/// Services and filters enrich this context instead of emitting scattered log lines.
/// </summary>
public interface IWideEventContext
{
    void SetBusiness(string key, object? value);
    void SetError(Exception exception);
    IReadOnlyDictionary<string, object?> Business { get; }
    object? Error { get; }
}

public sealed class WideEventContext : IWideEventContext
{
    private readonly Dictionary<string, object?> _business = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, object?> Business => _business;
    public object? Error { get; private set; }

    public void SetBusiness(string key, object? value)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        _business[key] = value;
    }

    public void SetError(Exception exception)
    {
        Error = new
        {
            type = exception.GetType().Name,
            message = exception.Message
        };
    }
}
```

#### Why This Works
Scoped lifetime memastikan data bisnis antar request tidak pernah tercampur, dan menjaga struktur `error` tetap aman (hanya `type` dan `message` tanpa membocorkan stack trace mentah ke JSON payload kecuali diperlukan di level debug/APM).

#### Micro-Check (Fast Feedback)
```bash
dotnet build src/Bookism.Shared/Bookism.Shared.csproj --no-restore
```
*Expected: Build succeeded dengan 0 error.*

---

### Step 3: Buat `WideEventMiddleware`
- **Target File**: `src/Bookism.Shared/Middleware/WideEventMiddleware.cs`
- **Action**: Create New File
- **Semantic Scope**: Canonical log line middleware

#### Conceptual Hint
Gunakan `Stopwatch.GetTimestamp()` sebelum `await _next(context)` dan `Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds` di blok `finally`. Di `finally`, baca `context.Response.StatusCode`, klaim `NameIdentifier` & `Role` dari `context.User`, serta `wideEventContext.Business`.

#### Complete Code
```csharp
using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Bookism.Shared.Logging;
using Bookism.Shared.Options;

namespace Bookism.Shared.Middleware;

/// <summary>
/// Emits exactly one canonical wide event (JSON log line) per HTTP request in a finally block,
/// consolidating timing, HTTP metadata, user identity, environment info, and business context.
/// </summary>
public sealed class WideEventMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger _logger;
    private readonly ServiceMetadataOptions _metadata;

    public WideEventMiddleware(
        RequestDelegate next,
        ILoggerFactory loggerFactory,
        IOptions<ServiceMetadataOptions> metadata)
    {
        _next = next;
        _logger = loggerFactory.CreateLogger("Bookism.Canonical");
        _metadata = metadata.Value;
    }

    public async Task InvokeAsync(HttpContext context, IWideEventContext wideEvent)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        Exception? unhandledException = null;

        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            unhandledException = ex;
            wideEvent.SetError(ex);
            throw;
        }
        finally
        {
            var durationMs = Math.Round(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, 2);
            var statusCode = unhandledException != null && context.Response.StatusCode < 500
                ? StatusCodes.Status500InternalServerError
                : context.Response.StatusCode;

            var outcome = statusCode >= 500
                ? "error"
                : statusCode >= 400
                    ? "client_error"
                    : "success";

            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var userRole = context.User.FindFirstValue(ClaimTypes.Role);

            var canonicalEvent = new Dictionary<string, object?>
            {
                ["timestamp"] = DateTime.UtcNow.ToString("o"),
                ["request_id"] = CorrelationMiddleware.GetTraceId(context),
                ["method"] = context.Request.Method,
                ["path"] = context.Request.Path.Value,
                ["status_code"] = statusCode,
                ["outcome"] = outcome,
                ["duration_ms"] = durationMs,
                ["client_ip"] = context.Connection.RemoteIpAddress?.ToString(),
                ["service"] = new
                {
                    name = _metadata.ServiceName,
                    version = _metadata.Version,
                    environment = _metadata.Environment,
                    commit_hash = _metadata.CommitHash,
                    region = _metadata.Region,
                    instance_id = _metadata.InstanceId
                },
                ["user"] = userId is null ? null : new
                {
                    id = userId,
                    role = userRole
                },
                ["business"] = wideEvent.Business.Count > 0 ? wideEvent.Business : null,
                ["error"] = wideEvent.Error
            };

            if (statusCode >= 500 || unhandledException != null)
            {
                _logger.LogError(unhandledException, "{@WideEvent}", canonicalEvent);
            }
            else
            {
                _logger.LogInformation("{@WideEvent}", canonicalEvent);
            }
        }
    }
}
```

#### Why This Works
`IWideEventContext` di-inject sebagai parameter `InvokeAsync` (bukan constructor) karena middleware di ASP.NET Core berumur *Singleton*. Dengan memancarkan log di `finally`, baik request sukses, 4xx, maupun 5xx tetap menghasilkan tepat satu canonical log line.

#### Micro-Check (Fast Feedback)
```bash
dotnet build src/Bookism.Shared/Bookism.Shared.csproj --no-restore
```

---

### Step 4: Perbarui `ApiExceptionFilter` agar Enrich Wide Event (Bukan Log Terpisah)
- **Target File**: `src/Bookism.Shared/Filters/ApiExceptionFilter.cs`
- **Action**: Modify
- **Semantic Scope**: `ApiExceptionFilter.OnException`
- **Search Anchor**: `search: "_logger.LogError(context.Exception, \"Unhandled exception occurred. TraceId: {TraceId}\", traceId);"`

#### Context & Anchored Diff
```diff
 using Microsoft.AspNetCore.Http;
 using Microsoft.AspNetCore.Mvc;
 using Microsoft.AspNetCore.Mvc.Filters;
-using Microsoft.Extensions.Logging;
 using Bookism.Shared.Dto;
+using Bookism.Shared.Logging;
 using Bookism.Shared.Middleware;
 
 namespace Bookism.Shared.Filters;
```
```diff
 public class ApiExceptionFilter : IExceptionFilter
 {
-    private readonly ILogger<ApiExceptionFilter> _logger;
+    private readonly IWideEventContext _wideEvent;
 
-    public ApiExceptionFilter(ILogger<ApiExceptionFilter> logger)
+    public ApiExceptionFilter(IWideEventContext wideEvent)
     {
-        _logger = logger;
+        _wideEvent = wideEvent;
     }
 
     public void OnException(ExceptionContext context)
     {
         var traceId = CorrelationMiddleware.GetTraceId(context.HttpContext);
 
-        _logger.LogError(context.Exception, "Unhandled exception occurred. TraceId: {TraceId}", traceId);
+        _wideEvent.SetError(context.Exception);
 
         var errorResponse = new ApiErrorResponse(new ApiErrorDetail(
             Message: "Terjadi kesalahan internal pada server",
```

#### Why This Works
Menghilangkan log error duplikat per request. `ApiExceptionFilter` tetap mengembalikan HTTP 500 envelope yang bersih ke client, sementara detail exception tercatat di canonical wide event yang dipancarkan oleh `WideEventMiddleware`.

#### Micro-Check (Fast Feedback)
```bash
dotnet build src/Bookism.Shared/Bookism.Shared.csproj --no-restore
```

---

### Step 5: Konfigurasi Single JSON Logger & Middleware Pipeline di `Program.cs`
- **Target File**: `src/Bookism.Api/Program.cs`
- **Action**: Modify
- **Semantic Scope**: Top-level builder & middleware pipeline
- **Search Anchor 1**: `search: "var builder = WebApplication.CreateBuilder(args);"`
- **Search Anchor 2**: `search: "app.UseMiddleware<CorrelationMiddleware>();"`

#### Context & Anchored Diff
```diff
 using Bookism.Shared.Dto;
 using Bookism.Shared.Filters;
+using Bookism.Shared.Logging;
 using Bookism.Shared.Middleware;
+using Bookism.Shared.Options;
 using Bookism.Shared.Services;
 
 var builder = WebApplication.CreateBuilder(args);
+
+// Single structured JSON logger for production observability
+builder.Logging.ClearProviders();
+builder.Logging.AddJsonConsole(opt =>
+{
+    opt.IncludeScopes = false;
+    opt.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
+    opt.UseUtcTimestamp = true;
+});
+
+// Environment characteristics & Wide Event accumulator
+builder.Services.Configure<ServiceMetadataOptions>(opt =>
+{
+    builder.Configuration.GetSection(ServiceMetadataOptions.SectionName).Bind(opt);
+    opt.Environment = builder.Environment.EnvironmentName;
+    opt.CommitHash = builder.Configuration["GIT_COMMIT_SHA"] ?? opt.CommitHash;
+    opt.Region = builder.Configuration["DEPLOYMENT_REGION"] ?? opt.Region;
+    opt.Version = builder.Configuration["SERVICE_VERSION"] ?? opt.Version;
+});
+builder.Services.AddScoped<IWideEventContext, WideEventContext>();
 
 // Shared Infrastructure: Redis Distributed Cache
```
```diff
 var app = builder.Build();
 
 app.UseMiddleware<CorrelationMiddleware>();
+app.UseMiddleware<WideEventMiddleware>();
 
 if (app.Environment.IsDevelopment())
```

#### Why This Works
`ClearProviders()` + `AddJsonConsole()` memastikan seluruh output log berformat JSON konsisten. Menempatkan `WideEventMiddleware` tepat setelah `CorrelationMiddleware` menjamin `TraceId` sudah tersedia sebelum wide event dimulai, dan `finally` berjalan setelah `UseAuthentication`/`UseAuthorization` sehingga klaim user terbaca.

#### Micro-Check (Fast Feedback)
```bash
dotnet build src/Bookism.Api/Bookism.Api.csproj --no-restore
```

---

### Step 6: Redam Log Noise Framework di `appsettings.json`
- **Target File**: `src/Bookism.Api/appsettings.json`
- **Action**: Modify
- **Semantic Scope**: `"Logging"` section
- **Search Anchor**: `search: "\"Microsoft.AspNetCore\": \"Warning\""`

#### Context & Anchored Diff
```diff
   "Logging": {
     "LogLevel": {
-      "Default": "Information",
-      "Microsoft.AspNetCore": "Warning"
+      "Default": "Warning",
+      "Bookism.Canonical": "Information",
+      "Microsoft.AspNetCore": "Warning",
+      "Microsoft.EntityFrameworkCore.Database.Command": "Warning"
     }
   },
```

#### Why This Works
Dengan `Default: Warning` dan `Bookism.Canonical: Information`, hanya canonical wide event yang muncul untuk request normal, sementara error/warning infrastruktur tetap tertangkap tanpa membanjiri log stream.

#### Micro-Check (Fast Feedback)
Validasi JSON valid dengan `python3 -m json.tool src/Bookism.Api/appsettings.json > /dev/null`.

---

### Step 7: Enrich Business Context di `BookService`
- **Target File**: `src/Modules/Bookism.Modules.Catalog/Services/BookService.cs`
- **Action**: Modify
- **Semantic Scope**: `BookService` constructor & `GetAllAsync` / `GetByIdAsync`
- **Search Anchor**: `search: "private readonly ICacheService _cache;"`

#### Context & Anchored Diff
```diff
 using Bookism.Modules.Catalog.Data;
+using Bookism.Shared.Logging;
 using Bookism.Shared.Services;
 using Bookism.Modules.Catalog.Dto;
```
```diff
     private readonly CatalogDbContext _db;
     private readonly ICacheService _cache;
+    private readonly IWideEventContext _wideEvent;
     private const string BookDetailCachePrefix = "books:";
     private const string BookListCachePrefix = "books:list:";
 
-    public BookService(CatalogDbContext db, ICacheService cache)
+    public BookService(CatalogDbContext db, ICacheService cache, IWideEventContext wideEvent)
     {
         _db = db;
         _cache = cache;
+        _wideEvent = wideEvent;
     }
```
Tambahkan enrichment di dalam `GetAllAsync`:
```diff
         // 1. Check Cache
         var cached = await _cache.GetAsync<BookListCacheEntry>(cacheKey, ct);
         if (cached != null)
         {
+            _wideEvent.SetBusiness("catalog.operation", "list_books");
+            _wideEvent.SetBusiness("cache.hit", true);
+            _wideEvent.SetBusiness("catalog.total_count", cached.TotalCount);
             return (cached.Items, cached.TotalCount);
         }
 
+        _wideEvent.SetBusiness("catalog.operation", "list_books");
+        _wideEvent.SetBusiness("cache.hit", false);
+        _wideEvent.SetBusiness("catalog.page", safePage);
+        _wideEvent.SetBusiness("catalog.limit", safeLimit);
+
         // 2. Fetch from database using Dapper
```

#### Why This Works
Service tidak memanggil `ILogger` sama sekali; ia hanya menempelkan dimensi bisnis (`cache.hit`, `catalog.operation`, `catalog.page`) ke `IWideEventContext` sehingga muncul otomatis di canonical log line akhir request.

#### Micro-Check (Fast Feedback)
```bash
dotnet build bookism.sln --no-restore
```

---

### Step 8: Tambahkan Dokumentasi ke `guides/`
- **Target File 1**: `guides/cheatsheet-logging.md` (Create New File)
- **Target File 2**: `guides/README.md` (Modify)
- **Search Anchor (`guides/README.md`)**: `search: "| [cheatsheet-background-and-observability.md]"`

#### Complete Code (`guides/cheatsheet-logging.md`)
```markdown
# Structured Logging & Wide Events (Canonical Log Lines)

Standar logging production untuk **Bookism (.NET 10 Modular Monolith)** menggunakan pola **Wide Events**: **1 event JSON kaya konteks per HTTP request**.

---

## 1. Prinsip Utama

1. **One Wide Event per Request**: Dipancarkan satu kali di blok `finally` oleh `WideEventMiddleware` (`Bookism.Canonical`).
2. **High Cardinality & Business Context**: Gunakan `IWideEventContext.SetBusiness(key, value)` di dalam scoped service/controller (misalnya `cache.hit`, `book.id`, `todo.id`) alih-alih memanggil `_logger.LogInformation(...)` berkali-kali.
3. **Environment Characteristics**: Setiap event otomatis menyertakan `service.name`, `service.version`, `service.environment`, `service.commit_hash`, `service.region`, dan `service.instance_id` via `ServiceMetadataOptions`.
4. **Two Log Levels Only**:
   - `Information` untuk `status_code < 500`.
   - `Error` untuk `status_code >= 500` atau unhandled exception.
5. **Single JSON Output**: Dikonfigurasi via `AddJsonConsole` di `Program.cs` dengan peredaman log framework di `appsettings.json`.

---

## 2. Contoh Enrichment di Scoped Service

```csharp
public class BookService : IBookService
{
    private readonly IWideEventContext _wideEvent;

    public async Task<BookDetailDto?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        _wideEvent.SetBusiness("catalog.operation", "get_book");
        _wideEvent.SetBusiness("book.id", id);
        // ...
    }
}
```

---

## 3. Anti-Pattern yang Dilarang

- Memanggil `_logger.LogInformation(...)` berulang kali di dalam satu request flow.
- Menyuntikkan `IWideEventContext` (Scoped) ke dalam service `Singleton` seperti `CacheService` (*captive dependency*).
- Mencatat string tidak terstruktur atau data sensitif (password, JWT token, PII mentah).
```

#### Context & Anchored Diff (`guides/README.md`)
```diff
 | [cheatsheet-testing.md](cheatsheet-testing.md) | xUnit/Moq/FluentAssertions, `IsRelational()` guard, `ModuleBoundaryTests`, `WebApplicationFactory` | Pengujian & SonarQube coverage |
 | [cheatsheet-background-and-observability.md](cheatsheet-background-and-observability.md) | `BackgroundService`, `System.Threading.Channels`, Polly v8, OutputCache, OpenTelemetry, `dotnet-counters` | Blueprint fitur Roadmap lanjutan |
+| [cheatsheet-logging.md](cheatsheet-logging.md) | Wide Events (Canonical Log Lines), `IWideEventContext`, `AddJsonConsole`, environment metadata | Standar logging production |
 | [seed_data.sql](seed_data.sql) | Data awal PostgreSQL (books, authors, publishers, categories, formats, junction tables) | Script SQL seed |
```

---

### Step 9: Tambahkan Unit Test untuk `WideEventMiddleware`
- **Target File**: `tests/Bookism.Shared.Tests/Middleware/WideEventMiddlewareTests.cs`
- **Action**: Create New File
- **Semantic Scope**: Unit tests untuk status 200 (Info), 500 (Error), dan business enrichment

#### Complete Code
```csharp
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Bookism.Shared.Logging;
using Bookism.Shared.Middleware;
using Bookism.Shared.Options;

namespace Bookism.Shared.Tests.Middleware;

public class WideEventMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_SuccessfulRequest_EmitsSingleInformationWideEvent()
    {
        var loggerMock = new Mock<ILogger>();
        var loggerFactoryMock = new Mock<ILoggerFactory>();
        loggerFactoryMock.Setup(f => f.CreateLogger("Bookism.Canonical")).Returns(loggerMock.Object);

        var metadata = Microsoft.Extensions.Options.Options.Create(new ServiceMetadataOptions
        {
            ServiceName = "bookism",
            Version = "1.0.0",
            Environment = "Test",
            CommitHash = "abc1234"
        });

        var wideEvent = new WideEventContext();
        var middleware = new WideEventMiddleware(ctx =>
        {
            wideEvent.SetBusiness("book.id", 42);
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        }, loggerFactoryMock.Object, metadata);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = "GET";
        httpContext.Request.Path = "/api/books/42";

        await middleware.InvokeAsync(httpContext, wideEvent);

        wideEvent.Business.Should().ContainKey("book.id").WhoseValue.Should().Be(42);
        loggerMock.Verify(
            x => x.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task InvokeAsync_UnhandledException_EmitsSingleErrorWideEventAndRethrows()
    {
        var loggerMock = new Mock<ILogger>();
        var loggerFactoryMock = new Mock<ILoggerFactory>();
        loggerFactoryMock.Setup(f => f.CreateLogger("Bookism.Canonical")).Returns(loggerMock.Object);

        var metadata = Microsoft.Extensions.Options.Options.Create(new ServiceMetadataOptions());
        var wideEvent = new WideEventContext();
        var middleware = new WideEventMiddleware(
            _ => throw new InvalidOperationException("DB down"),
            loggerFactoryMock.Object,
            metadata);

        var httpContext = new DefaultHttpContext();

        Func<Task> act = () => middleware.InvokeAsync(httpContext, wideEvent);

        await act.Should().ThrowAsync<InvalidOperationException>();
        wideEvent.Error.Should().NotBeNull();
        loggerMock.Verify(
            x => x.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<InvalidOperationException>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }
}
```

---

## 5. Verification & Testing

### Automated Verification
```bash
dotnet test tests/Bookism.Shared.Tests/Bookism.Shared.Tests.csproj
dotnet test bookism.sln
```
*(Catatan: Jika unit test existing di `Bookism.Shared.Tests` mem-mock `ApiExceptionFilter` atau `BookService`, perbarui constructor mock-nya agar menyertakan `IWideEventContext`.)*

### Manual Verification Checklist
- [ ] Jalankan API (`dotnet run --project src/Bookism.Api`) dan panggil `GET /api/books`.
- [ ] Pastikan console hanya mencetak **1 baris JSON** (`Bookism.Canonical`) berisi `request_id`, `duration_ms`, `service`, dan `business` (`cache.hit`, `catalog.operation`).
- [ ] Panggil endpoint yang memicu `500` atau unhandled exception, pastikan level log adalah `Error` dan field `error` terisi tanpa log duplikat.

---

## 6. Common Gotchas & Edge Cases

- **Captive Dependency (`Singleton` vs `Scoped`)**: `CacheService` didaftarkan sebagai `Singleton` di `Program.cs`. Jangan pernah menyuntikkan `IWideEventContext` (`Scoped`) ke `CacheService`; lakukan enrichment di service `Scoped` seperti `BookService` atau `TodoService`.
- **Urutan Middleware**: `WideEventMiddleware` wajib dipasang *setelah* `CorrelationMiddleware` agar `TraceId` konsisten dengan header `X-Request-ID`.
- **Constructor Test Lama**: Menambahkan `IWideEventContext` ke `ApiExceptionFilter` dan `BookService` akan mempengaruhi unit test yang menginstansiasi kedua class tersebut secara manual.

---

## 7. Knowledge Check & Reflection (Self-Quiz)
1. **Architectural Intent**: Mengapa kita mengumpulkan konteks bisnis ke `IWideEventContext` dan memancarkan log di blok `finally` middleware alih-alih memanggil `ILogger.LogInformation` di dalam `BookService` dan `AuthService`?
2. **DI & Concurrency**: Apa yang terjadi jika `IWideEventContext` didaftarkan sebagai `Singleton` alih-alih `Scoped`, atau disuntikkan langsung ke `CacheService`?
