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
5. **Single JSON Output**: Dikonfigurasi via **Serilog** (`CompactJsonFormatter`) di `Program.cs` dengan peredaman log framework di `appsettings.json`.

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
