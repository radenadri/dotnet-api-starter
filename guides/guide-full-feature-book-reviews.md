# Full-Feature End-to-End Guide: Membangun Modul `BookReviews`

Panduan *vertical slice* lengkap dari nol hingga siap production untuk menambahkan bounded-context module baru **`Bookism.Modules.Reviews`** ke arsitektur Modular Monolith **Bookism (.NET 10)**.

---

## Arsitektur & Kontrak Modul

```text
Bookism.Api (Program.cs)
  ├─ AddReviewsModule(Configuration)
  └─ AddApplicationPart(typeof(ReviewsModuleExtensions).Assembly)
        │
        ▼
Bookism.Modules.Reviews (Assembly terisolasi — TIDAK mereferensikan Identity/Catalog)
  ├─ CONTEXT.md                  (Domain glossary & batasan konteks)
  ├─ Models/BookReview.cs        (Entity dengan opaque BookId & UserId)
  ├─ Data/ReviewsDbContext.cs    (EF Core + PostgreSQL snake_case)
  ├─ Dto/ReviewDto.cs            (Request & Response DTOs)
  ├─ Validators/ReviewValidator.cs (FluentValidation → 422)
  ├─ Services/ReviewService.cs   (Hybrid CQS: Dapper Read + Cache-Aside, EF Core Write + Wide-Event)
  ├─ Controllers/ReviewController.cs (RESTful RML-2, Rate Limiting, Envelope)
  └─ ReviewsModuleExtensions.cs  (DI installer)
```

> **Aturan Modular Monolith ([ADR-0001](../docs/adr/0001-modular-monolith-boundaries.md))**:
> `Bookism.Modules.Reviews` hanya boleh mereferensikan `Bookism.Shared`. `UserId` (dari JWT `ClaimTypes.NameIdentifier`) dan `BookId` disimpan sebagai **opaque IDs** tanpa foreign key atau navigation property lintas modul.

---

## Step 1: Scaffold Project & Context Glossary

Buat project baru dan daftarkan ke `bookism.sln` serta `Bookism.Api.csproj`:

```bash
dotnet new classlib -n Bookism.Modules.Reviews -o src/Modules/Bookism.Modules.Reviews -f net10.0
dotnet sln bookism.sln add src/Modules/Bookism.Modules.Reviews/Bookism.Modules.Reviews.csproj --solution-folder src/Modules
dotnet add src/Modules/Bookism.Modules.Reviews/Bookism.Modules.Reviews.csproj reference src/Bookism.Shared/Bookism.Shared.csproj
dotnet add src/Bookism.Api/Bookism.Api.csproj reference src/Modules/Bookism.Modules.Reviews/Bookism.Modules.Reviews.csproj
```

Buat `src/Modules/Bookism.Modules.Reviews/CONTEXT.md`:

```markdown
# Reviews — Domain Glossary

- **BookReview**: Ulasan tertulis dan rating (1–5) yang dibuat oleh seorang Member untuk sebuah Book.
- **Reviewer**: Member pemilik ulasan yang diidentifikasi oleh `UserId` dari JWT claim. Hanya Reviewer yang dapat mengubah atau menghapus ulasannya sendiri (BOLA/IDOR protection).
- **BookId**: Referensi opaque ke Book di modul `Catalog` tanpa cross-module FK.
```

---

## Step 2: Domain Entity (`Models/BookReview.cs`)

```csharp
namespace Bookism.Modules.Reviews.Models;

/// <summary>
/// Represents a member's rating and written review for a catalog book.
/// Uses opaque UserId and BookId to preserve bounded-context isolation.
/// </summary>
public sealed class BookReview
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public Guid UserId { get; set; }
    public int Rating { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
}
```

---

## Step 3: EF Core `DbContext` & Migration (`Data/ReviewsDbContext.cs`)

```csharp
using Microsoft.EntityFrameworkCore;
using Bookism.Modules.Reviews.Models;

namespace Bookism.Modules.Reviews.Data;

public sealed class ReviewsDbContext : DbContext
{
    public ReviewsDbContext(DbContextOptions<ReviewsDbContext> options) : base(options) { }

    public DbSet<BookReview> BookReviews => Set<BookReview>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BookReview>(entity =>
        {
            entity.ToTable("book_reviews");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Rating).IsRequired();
            entity.Property(r => r.Comment).HasMaxLength(2000).IsRequired();
            entity.HasIndex(r => new { r.BookId, r.UserId })
                  .IsUnique()
                  .HasFilter("deleted_at IS NULL");
        });
    }
}
```

Generate migration dari root repository:

```bash
dotnet ef migrations add InitialReviews \
  --project src/Modules/Bookism.Modules.Reviews \
  --startup-project src/Bookism.Api \
  --context ReviewsDbContext
```

---

## Step 4: DTOs & FluentValidation (`Dto/ReviewDto.cs`, `Validators/ReviewValidator.cs`)

```csharp
// Dto/ReviewDto.cs
namespace Bookism.Modules.Reviews.Dto;

public record ReviewCreateDto(int BookId, int Rating, string Comment);
public record ReviewUpdateDto(int Rating, string Comment);
public record ReviewResponseDto(
    int Id,
    int BookId,
    Guid UserId,
    int Rating,
    string Comment,
    DateTime CreatedAt,
    DateTime? UpdatedAt
);
```

```csharp
// Validators/ReviewValidator.cs
using FluentValidation;
using Bookism.Modules.Reviews.Dto;

namespace Bookism.Modules.Reviews.Validators;

public sealed class ReviewCreateDtoValidator : AbstractValidator<ReviewCreateDto>
{
    public ReviewCreateDtoValidator()
    {
        RuleFor(x => x.BookId).GreaterThan(0);
        RuleFor(x => x.Rating).InclusiveBetween(1, 5);
        RuleFor(x => x.Comment).NotEmpty().MinimumLength(5).MaximumLength(2000);
    }
}

public sealed class ReviewUpdateDtoValidator : AbstractValidator<ReviewUpdateDto>
{
    public ReviewUpdateDtoValidator()
    {
        RuleFor(x => x.Rating).InclusiveBetween(1, 5);
        RuleFor(x => x.Comment).NotEmpty().MinimumLength(5).MaximumLength(2000);
    }
}
```

---

## Step 5: Hybrid CQS Service + Cache-Aside + Wide-Event (`Services/ReviewService.cs`)

Menggabungkan:
- **Dapper** untuk query baca (`GetByBookIdAsync`) dengan `CancellationToken` via `CommandDefinition`.
- **Redis Cache-Aside** (`ICacheService`) + prefix eviction (`reviews:book:{bookId}:`) saat mutasi.
- **EF Core** untuk command tulis (`CreateAsync`, `UpdateAsync`, `DeleteAsync`) dengan validasi kepemilikan `UserId`.
- **Wide-Event Enrichment** via `IWideEventContext.SetBusiness(...)` tanpa scattered `ILogger` calls.

```csharp
using Dapper;
using Microsoft.EntityFrameworkCore;
using Bookism.Modules.Reviews.Data;
using Bookism.Modules.Reviews.Dto;
using Bookism.Modules.Reviews.Models;
using Bookism.Shared.Logging;
using Bookism.Shared.Services;

namespace Bookism.Modules.Reviews.Services;

public interface IReviewService
{
    Task<(IEnumerable<ReviewResponseDto> Items, int TotalCount)> GetByBookIdAsync(
        int bookId, int page, int limit, CancellationToken ct = default);
    Task<ReviewResponseDto> CreateAsync(ReviewCreateDto dto, Guid userId, CancellationToken ct = default);
    Task<ReviewResponseDto?> UpdateAsync(int id, ReviewUpdateDto dto, Guid userId, CancellationToken ct = default);
    Task<bool> DeleteAsync(int id, Guid userId, CancellationToken ct = default);
}

public sealed class ReviewService : IReviewService
{
    private readonly ReviewsDbContext _db;
    private readonly ICacheService _cache;
    private readonly IWideEventContext _wideEvent;

    private record ReviewListCacheEntry(List<ReviewResponseDto> Items, int TotalCount);

    public ReviewService(ReviewsDbContext db, ICacheService cache, IWideEventContext wideEvent)
    {
        _db = db;
        _cache = cache;
        _wideEvent = wideEvent;
    }

    public async Task<(IEnumerable<ReviewResponseDto> Items, int TotalCount)> GetByBookIdAsync(
        int bookId, int page, int limit, CancellationToken ct = default)
    {
        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit is < 1 or > 50 ? 10 : limit;
        var cacheKey = $"reviews:book:{bookId}:p{safePage}:l{safeLimit}";

        _wideEvent.SetBusiness("reviews.operation", "list_by_book");
        _wideEvent.SetBusiness("book.id", bookId);

        var cached = await _cache.GetAsync<ReviewListCacheEntry>(cacheKey, ct);
        if (cached is not null)
        {
            _wideEvent.SetBusiness("cache.hit", true);
            return (cached.Items, cached.TotalCount);
        }

        _wideEvent.SetBusiness("cache.hit", false);

        var conn = _db.Database.GetDbConnection();
        const string countSql = """
            SELECT COUNT(1) FROM book_reviews
            WHERE book_id = @BookId AND deleted_at IS NULL;
            """;

        var total = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, new { BookId = bookId }, cancellationToken: ct));

        if (total == 0) return (Array.Empty<ReviewResponseDto>(), 0);

        const string listSql = """
            SELECT id AS Id, book_id AS BookId, user_id AS UserId,
                   rating AS Rating, comment AS Comment,
                   created_at AS CreatedAt, updated_at AS UpdatedAt
            FROM book_reviews
            WHERE book_id = @BookId AND deleted_at IS NULL
            ORDER BY created_at DESC
            LIMIT @Limit OFFSET @Offset;
            """;

        var items = (await conn.QueryAsync<ReviewResponseDto>(
            new CommandDefinition(listSql, new
            {
                BookId = bookId,
                Limit = safeLimit,
                Offset = (safePage - 1) * safeLimit
            }, cancellationToken: ct))).ToList();

        await _cache.SetAsync(cacheKey, new ReviewListCacheEntry(items, total), TimeSpan.FromMinutes(5), ct: ct);
        return (items, total);
    }

    public async Task<ReviewResponseDto> CreateAsync(ReviewCreateDto dto, Guid userId, CancellationToken ct = default)
    {
        var entity = new BookReview
        {
            BookId = dto.BookId,
            UserId = userId,
            Rating = dto.Rating,
            Comment = dto.Comment.Trim()
        };

        _db.BookReviews.Add(entity);
        await _db.SaveChangesAsync(ct);

        _wideEvent.SetBusiness("reviews.operation", "create");
        _wideEvent.SetBusiness("review.id", entity.Id);
        _wideEvent.SetBusiness("book.id", entity.BookId);
        _wideEvent.SetBusiness("review.rating", entity.Rating);

        await _cache.RemoveByPrefixAsync($"reviews:book:{entity.BookId}:", ct);

        return new ReviewResponseDto(
            entity.Id, entity.BookId, entity.UserId,
            entity.Rating, entity.Comment, entity.CreatedAt, entity.UpdatedAt);
    }

    public async Task<ReviewResponseDto?> UpdateAsync(int id, ReviewUpdateDto dto, Guid userId, CancellationToken ct = default)
    {
        var entity = await _db.BookReviews
            .FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId && r.DeletedAt == null, ct);

        if (entity is null) return null;

        entity.Rating = dto.Rating;
        entity.Comment = dto.Comment.Trim();
        entity.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        await _cache.RemoveByPrefixAsync($"reviews:book:{entity.BookId}:", ct);

        _wideEvent.SetBusiness("reviews.operation", "update");
        _wideEvent.SetBusiness("review.id", entity.Id);

        return new ReviewResponseDto(
            entity.Id, entity.BookId, entity.UserId,
            entity.Rating, entity.Comment, entity.CreatedAt, entity.UpdatedAt);
    }

    public async Task<bool> DeleteAsync(int id, Guid userId, CancellationToken ct = default)
    {
        var entity = await _db.BookReviews
            .FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId && r.DeletedAt == null, ct);

        if (entity is null) return false;

        entity.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _cache.RemoveByPrefixAsync($"reviews:book:{entity.BookId}:", ct);

        _wideEvent.SetBusiness("reviews.operation", "soft_delete");
        _wideEvent.SetBusiness("review.id", entity.Id);
        return true;
    }
}
```

---

## Step 6: RESTful Controller (`Controllers/ReviewController.cs`)

```csharp
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Bookism.Modules.Reviews.Dto;
using Bookism.Modules.Reviews.Services;
using Bookism.Shared.Dto;
using Bookism.Shared.Middleware;

namespace Bookism.Modules.Reviews.Controllers;

[ApiController]
[Route("api/reviews")]
[EnableRateLimiting("public-policy")]
public sealed class ReviewController : ControllerBase
{
    private readonly IReviewService _reviews;

    public ReviewController(IReviewService reviews) => _reviews = reviews;

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private string TraceId => CorrelationMiddleware.GetTraceId(HttpContext);

    [HttpGet("book/{bookId:int}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetByBookId(
        int bookId, [FromQuery] int page = 1, [FromQuery] int limit = 10, CancellationToken ct = default)
    {
        var safePage = page < 1 ? 1 : page;
        var safeLimit = limit is < 1 or > 50 ? 10 : limit;

        var (items, total) = await _reviews.GetByBookIdAsync(bookId, safePage, safeLimit, ct);
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)safeLimit);

        var paged = new PagedData<ReviewResponseDto>(
            items, new PaginationMeta(safePage, safeLimit, totalPages, total));

        return Ok(ApiResponse<PagedData<ReviewResponseDto>>.Create("Ulasan berhasil diambil", paged));
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Create([FromBody] ReviewCreateDto dto, CancellationToken ct)
    {
        var created = await _reviews.CreateAsync(dto, UserId, ct);
        return StatusCode(
            StatusCodes.Status201Created,
            ApiResponse<ReviewResponseDto>.Create("Ulasan berhasil dibuat", created));
    }

    [HttpPut("{id:int}")]
    [Authorize]
    public async Task<IActionResult> Update(int id, [FromBody] ReviewUpdateDto dto, CancellationToken ct)
    {
        var updated = await _reviews.UpdateAsync(id, dto, UserId, ct);
        if (updated is null)
        {
            return NotFound(new ApiErrorResponse(new ApiErrorDetail("Ulasan tidak ditemukan", TraceId)));
        }
        return Ok(ApiResponse<ReviewResponseDto>.Create("Ulasan berhasil diperbarui", updated));
    }

    [HttpDelete("{id:int}")]
    [Authorize]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var deleted = await _reviews.DeleteAsync(id, UserId, ct);
        if (!deleted)
        {
            return NotFound(new ApiErrorResponse(new ApiErrorDetail("Ulasan tidak ditemukan", TraceId)));
        }
        return NoContent();
    }
}
```

---

## Step 7: Module Installer & Composition Root (`ReviewsModuleExtensions.cs` + `Program.cs`)

```csharp
// src/Modules/Bookism.Modules.Reviews/ReviewsModuleExtensions.cs
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Bookism.Modules.Reviews.Data;
using Bookism.Modules.Reviews.Services;
using Bookism.Modules.Reviews.Validators;

namespace Bookism.Modules.Reviews;

public static class ReviewsModuleExtensions
{
    public static IServiceCollection AddReviewsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ReviewsDbContext>(opt =>
            opt.UseNpgsql(configuration.GetConnectionString("DefaultConnection"))
               .UseSnakeCaseNamingConvention());

        services.AddScoped<IReviewService, ReviewService>();
        services.AddValidatorsFromAssemblyContaining<ReviewCreateDtoValidator>();
        return services;
    }
}
```

Daftarkan di `src/Bookism.Api/Program.cs`:
1. `builder.Services.AddReviewsModule(builder.Configuration);`
2. `.AddApplicationPart(typeof(ReviewsModuleExtensions).Assembly)` pada `AddControllers(...)`.

---

## Step 8: Testing (Unit + Architecture Boundary)

1. **Architecture Test (`tests/Bookism.Architecture.Tests/ModuleBoundaryTests.cs`)**:
   Tambahkan assertion bahwa `ReviewsAssembly` tidak mereferensikan `Identity`, `Catalog`, atau `Todos`, dan sebaliknya.
2. **Service Unit Test (`tests/Modules/Bookism.Modules.Reviews.Tests`)**:
   Gunakan EF Core `UseInMemoryDatabase` + `Mock<ICacheService>` + `new WideEventContext()` untuk menguji `CreateAsync`, `UpdateAsync` (termasuk BOLA check saat `UserId` berbeda), dan `DeleteAsync`.

```bash
dotnet test bookism.sln
```
