# Bookism Engineering Guides

Koleksi referensi teknis, pola arsitektur, dan data seed untuk pengembangan **Bookism Web API** (.NET 10 / 2-project Vertical Slice).

---

## Daftar Panduan

| Panduan | Fokus Materi | Keterangan |
| :--- | :--- | :--- |
| [cheatsheet-vertical-slice.md](cheatsheet-vertical-slice.md) | Struktur 2 `.csproj`, `Features/`, `Common/`, `AppDbContext`, dan cara menambah fitur baru | Arsitektur inti `Bookism` |
| [cheatsheet-controllers.md](cheatsheet-controllers.md) | Konvensi URL, parameter binding, `CancellationToken`, response envelope, dan health probes | Standar HTTP & RESTful API |
| [cheatsheet-ef-dapper.md](cheatsheet-ef-dapper.md) | Hybrid CQS (Dapper read + EF Core write), `AsNoTracking`, `AsSplitQuery`, transaksi | Akses data PostgreSQL 17 |
| [cheatsheet-caching-security.md](cheatsheet-caching-security.md) | Redis Cache-Aside, prefix eviction, `JwtOptions` (`ValidateOnStart`), HttpOnly cookies, Rate Limiting | Caching & keamanan |
| [cheatsheet-testing.md](cheatsheet-testing.md) | xUnit/Moq/Shouldly, `IsRelational()` guard, `Bookism.Tests`, `WebApplicationFactory` | Pengujian & SonarQube coverage |
| [cheatsheet-background-and-observability.md](cheatsheet-background-and-observability.md) | `BackgroundService`, `System.Threading.Channels`, Polly v8, OutputCache, OpenTelemetry, `dotnet-counters` | Blueprint fitur Roadmap lanjutan |
| [cheatsheet-logging.md](cheatsheet-logging.md) | Wide Events (Canonical Log Lines), `IWideEventContext`, Serilog `CompactJsonFormatter`, environment metadata | Standar logging production |
| [guide-full-feature-book-reviews.md](guide-full-feature-book-reviews.md) | Panduan end-to-end membangun fitur `Reviews` (`Features/Reviews`, `AppDbContext`, EF/Dapper, Cache, Wide-Event, Test) | Full-feature vertical slice |
| [seed_data.sql](seed_data.sql) | Data awal PostgreSQL (books, authors, publishers, categories, formats, junction tables) | Script SQL seed |

---

## Referensi Arsitektur Terkait

- **Peta Konteks (DDD)**: [`CONTEXT-MAP.md`](../CONTEXT-MAP.md)
- **Keputusan Arsitektur**: [`docs/adr/0001-modular-monolith-boundaries.md`](../docs/adr/0001-modular-monolith-boundaries.md)
- **Roadmap Pembelajaran**: [`guides/bookism/ROADMAP.md`](../../../guides/bookism/ROADMAP.md)
