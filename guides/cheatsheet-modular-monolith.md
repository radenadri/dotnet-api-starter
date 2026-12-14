# Modular Monolith & Bounded Context Cheatsheet

Panduan arsitektur **Assembly-Enforced Modular Monolith** pada `Bookism` (.NET 10), mencakup pemisahan proyek, bounded-context `DbContext`, *ubiquitous language* (`CONTEXT.md`), *composition root*, dan pengujian batas modul.

---

## 1. Struktur Proyek & Ketergantungan (Dependency Graph)

```mermaid
flowchart TB
    Api["Bookism.Api (Host / Composition Root)"]
    Identity["Bookism.Modules.Identity"]
    Catalog["Bookism.Modules.Catalog"]
    Todos["Bookism.Modules.Todos"]
    Shared["Bookism.Shared (Cross-Cutting Primitives)"]

    Api --> Identity
    Api --> Catalog
    Api --> Todos
    Api --> Shared

    Identity --> Shared
    Catalog --> Shared
    Todos --> Shared
```

### Aturan Emas Batas Modul
1. **Dilarang Cross-Module Project Reference**: `Identity`, `Catalog`, dan `Todos` hanya boleh mereferensikan `Bookism.Shared`.
2. **Dilarang Cross-Module EF Core Navigation**: Entitas di modul A (misal `TodoItem`) **tidak boleh** memiliki navigation property ke entitas di modul B (`User`). Cukup simpan `Guid UserId` sebagai *opaque external identifier*.
3. **Satu `DbContext` per Modul**: `IdentityDbContext`, `CatalogDbContext`, dan `TodosDbContext` masing-masing hanya mendaftarkan entitas miliknya sendiri.
4. **Satu Entry Point DI per Modul**: Setiap modul mengekspor extension method `Add*Module(this IServiceCollection, IConfiguration)`.

---

## 2. Composition Root & Controller Discovery (`Bookism.Api`)

Karena controller berada di assembly modul yang terpisah dari `Bookism.Api`, ASP.NET Core MVC memerlukan pendaftaran `ApplicationPart` secara eksplisit di `src/Bookism.Api/Program.cs`:

```csharp
// 1. Daftarkan layanan tiap modul
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);
builder.Services.AddTodosModule(builder.Configuration);

// 2. Daftarkan assembly controller tiap modul agar routing ditemukan
builder.Services.AddControllers(opt =>
{
    opt.Filters.Add<ApiExceptionFilter>();
})
.AddApplicationPart(typeof(IdentityModuleExtensions).Assembly)
.AddApplicationPart(typeof(CatalogModuleExtensions).Assembly)
.AddApplicationPart(typeof(TodosModuleExtensions).Assembly);
```

---

## 3. Decoupled Health Check (`IDatabaseHealthCheck`)

Agar `HealthController` di `Bookism.Api` tidak terikat langsung pada `IdentityDbContext` atau `CatalogDbContext`, `Bookism.Shared` mendefinisikan interface minimal:

```csharp
// Bookism.Shared/Health/IDatabaseHealthCheck.cs
public interface IDatabaseHealthCheck
{
    Task<bool> CanConnectAsync(CancellationToken ct = default);
}
```

Modul `Identity` mengimplementasikan interface ini pada `IdentityDbContext` dan mendaftarkannya di `IdentityModuleExtensions`:

```csharp
services.AddScoped<IDatabaseHealthCheck>(sp => sp.GetRequiredService<IdentityDbContext>());
```

---

## 4. Menambah Modul Baru (Checklist 5 Langkah)

Misalkan ingin menambah modul `Reviews` (`Bookism.Modules.Reviews`):

1. **Buat Proyek Class Library**:
   - Tambahkan `src/Modules/Bookism.Modules.Reviews/Bookism.Modules.Reviews.csproj` (`net10.0`, `<FrameworkReference Include="Microsoft.AspNetCore.App" />`).
   - Referensikan hanya `..\..\Bookism.Shared\Bookism.Shared.csproj`.
2. **Domain Glossary**:
   - Buat `src/Modules/Bookism.Modules.Reviews/CONTEXT.md` (istilah domain murni tanpa detail teknis) dan perbarui `CONTEXT-MAP.md`.
3. **DbContext & Installer**:
   - Buat `ReviewsDbContext` dan `ReviewsModuleExtensions.AddReviewsModule(...)`.
4. **Daftarkan di Host (`Bookism.Api`)**:
   - Tambahkan `<ProjectReference>` di `Bookism.Api.csproj`.
   - Panggil `builder.Services.AddReviewsModule(builder.Configuration)` dan `.AddApplicationPart(typeof(ReviewsModuleExtensions).Assembly)` di `Program.cs`.
5. **Daftarkan di Solution & Architecture Tests**:
   - Jalankan `dotnet sln bookism.sln add src/Modules/Bookism.Modules.Reviews/Bookism.Modules.Reviews.csproj`.
   - Tambahkan assertion pada `ModuleBoundaryTests.cs`.

---

## 5. Domain Modeling Artifacts

- **Peta Konteks**: [`CONTEXT-MAP.md`](../CONTEXT-MAP.md)
- **Glosarium Modul**:
  - [`src/Modules/Bookism.Modules.Identity/CONTEXT.md`](../src/Modules/Bookism.Modules.Identity/CONTEXT.md)
  - [`src/Modules/Bookism.Modules.Catalog/CONTEXT.md`](../src/Modules/Bookism.Modules.Catalog/CONTEXT.md)
  - [`src/Modules/Bookism.Modules.Todos/CONTEXT.md`](../src/Modules/Bookism.Modules.Todos/CONTEXT.md)
- **Architectural Decision Record**: [`docs/adr/0001-modular-monolith-boundaries.md`](../docs/adr/0001-modular-monolith-boundaries.md)
