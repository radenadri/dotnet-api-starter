# Bookism Engineering Guides

Koleksi referensi teknis, pola arsitektur, dan data seed untuk pengembangan **Bookism Web API** (.NET 10 / Modular Monolith).

---

## Daftar Panduan

| Panduan | Fokus Materi | Keterangan |
| :--- | :--- | :--- |
| [cheatsheet-modular-monolith.md](cheatsheet-modular-monolith.md) | Assembly isolation, `Add*Module`, `AddApplicationPart`, `IDatabaseHealthCheck`, cara menambah modul baru | Arsitektur inti `Bookism` |
| [cheatsheet-controllers.md](cheatsheet-controllers.md) | Konvensi URL, parameter binding, `CancellationToken`, response envelope, dan health probes | Standar HTTP & RESTful API |
| [cheatsheet-ef-dapper.md](cheatsheet-ef-dapper.md) | Hybrid CQS (Dapper read + EF Core write), `AsNoTracking`, `AsSplitQuery`, transaksi | Akses data PostgreSQL 17 |
| [cheatsheet-caching-security.md](cheatsheet-caching-security.md) | Redis Cache-Aside, prefix eviction, `JwtOptions` (`ValidateOnStart`), HttpOnly cookies, Rate Limiting | Caching & keamanan |
| [cheatsheet-testing.md](cheatsheet-testing.md) | xUnit/Moq/FluentAssertions, `IsRelational()` guard, `ModuleBoundaryTests`, `WebApplicationFactory` | Pengujian & SonarQube coverage |
| [cheatsheet-background-and-observability.md](cheatsheet-background-and-observability.md) | `BackgroundService`, `System.Threading.Channels`, Polly v8, OutputCache, OpenTelemetry, `dotnet-counters` | Blueprint fitur Roadmap lanjutan |
| [cheatsheet-logging.md](cheatsheet-logging.md) | Wide Events (Canonical Log Lines), `IWideEventContext`, `AddJsonConsole`, environment metadata | Standar logging production |
| [guide-full-feature-book-reviews.md](guide-full-feature-book-reviews.md) | Panduan end-to-end membangun modul `BookReviews` (Model, EF/Dapper, Cache, Wide-Event, Controller, Test) | Full-feature vertical slice |
| [seed_data.sql](seed_data.sql) | Data awal PostgreSQL (books, authors, publishers, categories, formats, junction tables) | Script SQL seed |

---

## Referensi Arsitektur Terkait

- **Peta Konteks (DDD)**: [`CONTEXT-MAP.md`](../CONTEXT-MAP.md)
- **Keputusan Arsitektur**: [`docs/adr/0001-modular-monolith-boundaries.md`](../docs/adr/0001-modular-monolith-boundaries.md)
- **Roadmap Pembelajaran**: [`guides/bookism/ROADMAP.md`](../../../guides/bookism/ROADMAP.md)
