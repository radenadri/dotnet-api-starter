# Vertical Slice Structure Cheatsheet (`Bookism`)

Panduan arsitektur **2-project Vertical Slice (`Features/`)** pada **Bookism (.NET 10)** yang menggantikan struktur multi-assembly Modular Monolith agar lebih ringkas, cepat dipahami, dan mudah dikembangkan.

---

## 1. Peta Struktur Project

```text
bookism/
├── src/Bookism.Api/
│   ├── Bookism.Api.csproj            # 1 project API tunggal
│   ├── Program.cs                    # Composition root (DI, Auth, RateLimiter, Middleware)
│   ├── Data/
│   │   └── AppDbContext.cs           # 1 DbContext tunggal (tabel snake_case PostgreSQL)
│   ├── Common/                       # Infrastruktur lintas fitur
│   │   ├── Dto/ApiResponse.cs
│   │   ├── Filters/ApiExceptionFilter.cs
│   │   ├── Health/HealthController.cs
│   │   ├── Logging/WideEventContext.cs
│   │   ├── Middleware/CorrelationMiddleware.cs
│   │   ├── Middleware/WideEventMiddleware.cs
│   │   ├── Options/ServiceMetadataOptions.cs
│   │   └── Services/CacheService.cs
│   └── Features/                     # Vertical Slice per domain
│       ├── Auth/                     # Controllers, Dto, Models, Options, Services, Validators
│       ├── Books/                    # Controllers, Dto, Models, Services, Validators
│       └── Todos/                    # Controllers, Dto, Models, Services, Validators
└── tests/Bookism.Tests/
    ├── Bookism.Tests.csproj          # 1 project xUnit tunggal
    ├── Common/
    └── Features/{Auth,Books,Todos}/
```

---

## 2. Prinsip Utama

1. **Colocate by Feature**: Semua file untuk satu domain (`Controllers`, `Services`, `Dto`, `Models`, `Validators`) berada di dalam `src/Bookism.Api/Features/<Feature>/`.
2. **One `AppDbContext`**: Semua entitas (`User`, `Book`, `Author`, `Publisher`, `Category`, `Format`, `BookAuthor`, `BookCategory`, `TodoItem`) didaftarkan di `src/Bookism.Api/Data/AppDbContext.cs` dengan nama tabel `snake_case`.
3. **Zero Assembly Ceremony**: Tidak perlu `*ModuleExtensions.cs` maupun `.AddApplicationPart(...)`—ASP.NET Core otomatis menemukan semua controller, dan `builder.Services.AddValidatorsFromAssemblyContaining<Program>()` mendaftarkan seluruh FluentValidation validator dalam satu baris.
4. **Shared Cross-Cutting di `Common/`**: `ApiResponse<T>`, `CacheService`, `CorrelationMiddleware`, `WideEventMiddleware`, `ApiExceptionFilter`, dan `HealthController` tinggal di `src/Bookism.Api/Common/`.

---

## 3. Cara Menambah Fitur Baru (Quick Checklist)

Misalkan ingin menambah fitur `Reviews`:
1. Buat folder `src/Bookism.Api/Features/Reviews/` berisi `Models/`, `Dto/`, `Validators/`, `Services/`, `Controllers/`.
2. Tambahkan `DbSet<BookReview>` dan mapping tabel `book_reviews` di `src/Bookism.Api/Data/AppDbContext.cs`.
3. Daftarkan service di `src/Bookism.Api/Program.cs`:
   ```csharp
   builder.Services.AddScoped<IReviewService, ReviewService>();
   ```
4. Buat migrasi EF Core:
   ```bash
   dotnet ef migrations add AddReviews --project src/Bookism.Api
   ```
5. Tambahkan unit test di `tests/Bookism.Tests/Features/Reviews/` dan jalankan `dotnet test bookism.sln`.

Lihat panduan lengkap end-to-end di [`guide-full-feature-book-reviews.md`](guide-full-feature-book-reviews.md).
