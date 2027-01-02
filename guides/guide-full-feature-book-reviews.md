# Full-Feature End-to-End Guide: Membangun Fitur `Reviews`

Panduan *vertical slice* lengkap dari nol hingga siap production untuk menambahkan fitur baru **`Reviews`** ke struktur **2-project Vertical Slice** **Bookism (.NET 10)**.

---

## Struktur Folder Fitur

```text
src/Bookism.Api/
  ├─ Data/AppDbContext.cs                   # Tambahkan DbSet<BookReview> & mapping book_reviews
  ├─ Program.cs                             # Daftarkan builder.Services.AddScoped<IReviewService, ReviewService>()
  └─ Features/Reviews/
      ├─ Models/BookReview.cs               # Entity ulasan & rating
      ├─ Dto/ReviewDto.cs                   # Request & Response DTOs
      ├─ Validators/ReviewValidator.cs      # FluentValidation (otomatis di-scan!)
      ├─ Services/ReviewService.cs          # Hybrid CQS: Dapper Read + Cache-Aside, EF Core Write + Wide-Event
      └─ Controllers/ReviewController.cs    # RESTful RML-2, Rate Limiting, Envelope

tests/Bookism.Tests/
  └─ Features/Reviews/
      └─ ReviewServiceTests.cs              # Unit test dengan EF InMemory + Moq + WideEventContext
```

---

## Step 1: Domain Entity (`Features/Reviews/Models/BookReview.cs`)

```csharp
namespace Bookism.Api.Features.Reviews.Models;

/// <summary>
/// Represents a member's rating and written review for a catalog book.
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

## Step 2: Daftarkan ke `Data/AppDbContext.cs` & Buat Migration

Tambahkan `using Bookism.Api.Features.Reviews.Models;`, `DbSet<BookReview>`, dan konfigurasi tabel di `OnModelCreating`:

```csharp
public DbSet<BookReview> BookReviews => Set<BookReview>();

// Di dalam OnModelCreating(ModelBuilder modelBuilder):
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
```

Generate migration dari root repository:

```bash
dotnet ef migrations add AddReviews --project src/Bookism.Api
```

---

## Step 3: DTOs & FluentValidation

Karena `Program.cs` sudah memanggil `builder.Services.AddValidatorsFromAssemblyContaining<Program>()`, validator baru otomatis terdeteksi tanpa registrasi manual.

```csharp
// src/Bookism.Api/Features/Reviews/Dto/ReviewDto.cs
namespace Bookism.Api.Features.Reviews.Dto;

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
// src/Bookism.Api/Features/Reviews/Validators/ReviewValidator.cs
using FluentValidation;
using Bookism.Api.Features.Reviews.Dto;

namespace Bookism.Api.Features.Reviews.Validators;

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

## Step 4: Hybrid CQS Service + Cache-Aside + Wide-Event

Menggabungkan:
- **Dapper** untuk query baca (`GetByBookIdAsync`) dengan `CancellationToken` via `CommandDefinition`.
- **Redis Cache-Aside** (`ICacheService`) + prefix eviction (`reviews:book:{bookId}:`) saat mutasi.
- **EF Core** untuk command tulis (`CreateAsync`, `UpdateAsync`, `DeleteAsync`) dengan validasi kepemilikan `UserId` (BOLA/IDOR protection).
- **Wide-Event Enrichment** via `IWideEventContext.SetBusiness(...)` tanpa scattered `ILogger` calls.

```csharp
// src/Bookism.Api/Features/Reviews/Services/ReviewService.cs
using Dapper;
using Microsoft.EntityFrameworkCore;
using Bookism.Api.Common.Logging;
using Bookism.Api.Common.Services;
using Bookism.Api.Data;
using Bookism.Api.Features.Reviews.Dto;
using Bookism.Api.Features.Reviews.Models;

namespace Bookism.Api.Features.Reviews.Services;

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
    private readonly AppDbContext _db;
    private readonly ICacheService _cache;
    private readonly IWideEventContext _wideEvent;

    private record ReviewListCacheEntry(List<ReviewResponseDto> Items, int TotalCount);

    public ReviewService(AppDbContext db, ICacheService cache, IWideEventContext wideEvent)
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

## Step 5: RESTful Controller (`Features/Reviews/Controllers/ReviewController.cs`)

Controller otomatis ditemukan oleh `AddControllers()` tanpa `AddApplicationPart`:

```csharp
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Bookism.Api.Common.Dto;
using Bookism.Api.Common.Middleware;
using Bookism.Api.Features.Reviews.Dto;
using Bookism.Api.Features.Reviews.Services;

namespace Bookism.Api.Features.Reviews.Controllers;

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

## Step 6: Registrasi Service di `Program.cs`

Cukup tambahkan satu baris di bagian `// Feature Services`:

```csharp
using Bookism.Api.Features.Reviews.Services;

builder.Services.AddScoped<IReviewService, ReviewService>();
```

---

## Step 7: Unit Test (`tests/Bookism.Tests/Features/Reviews/`)

Tambahkan unit test menggunakan EF Core `UseInMemoryDatabase` + `AppDbContext` + `Mock<ICacheService>` + `new WideEventContext()` untuk menguji `CreateAsync`, `UpdateAsync` (termasuk validasi BOLA saat `UserId` berbeda), dan `DeleteAsync`, lalu jalankan:

```bash
dotnet test bookism.sln --filter "FullyQualifiedName~Features.Reviews"
```
