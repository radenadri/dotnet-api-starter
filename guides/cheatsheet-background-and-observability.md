# Background Processing, Output Caching & Observability Blueprint

Panduan implementasi fitur lanjutan dari [`guides/bookism/ROADMAP.md`](../../../guides/bookism/ROADMAP.md) yang siap diterapkan pada arsitektur Modular Monolith `Bookism` (.NET 10).

---

## 1. Native Background Worker & `System.Threading.Channels`

Gunakan `Channel<T>` berkapasitas terbatas (*bounded*) untuk memproses pekerjaan asinkron ringan (misalnya *audit log*, *cache warm-up*, atau *domain event dispatch*) tanpa memblokir HTTP request thread:

```csharp
// 1. Registrasi Bounded Channel (Singleton) di Program.cs / Common/
builder.Services.AddSingleton(_ =>
    Channel.CreateBounded<AuditEvent>(new BoundedChannelOptions(1_000)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true
    }));

// 2. BackgroundService Consumer
public sealed class AuditWorker : BackgroundService
{
    private readonly ChannelReader<AuditEvent> _reader;
    private readonly ILogger<AuditWorker> _logger;

    public AuditWorker(Channel<AuditEvent> channel, ILogger<AuditWorker> logger)
    {
        _reader = channel.Reader;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var evt in _reader.ReadAllAsync(stoppingToken))
        {
            _logger.LogInformation("Processed event {EventType} at {Timestamp}", evt.Type, evt.OccurredAt);
        }
    }
}
```

---

## 2. Resilience & Retry Policy (`Microsoft.Extensions.Resilience` / Polly v8)

Untuk panggilan eksternal atau operasi transien yang rentan timeout, gunakan `ResiliencePipeline` standar .NET 10:

```csharp
builder.Services.AddResiliencePipeline("external-http", pipeline =>
{
    pipeline.AddRetry(new RetryStrategyOptions
    {
        MaxRetryAttempts = 3,
        Delay = TimeSpan.FromMilliseconds(200),
        BackoffType = DelayBackoffType.Exponential,
        UseJitter = true
    });
    pipeline.AddTimeout(TimeSpan.FromSeconds(5));
});
```

---

## 3. Native Output Caching dengan Tag-Based Eviction (.NET 8/10)

Selain Redis `ICacheService` pada service layer, HTTP response publik (`GET /api/books`) dapat di-cache langsung di ASP.NET Core middleware:

```csharp
// Program.cs
builder.Services.AddOutputCache(opt =>
{
    opt.AddPolicy("BooksCatalog", policy =>
        policy.Expire(TimeSpan.FromMinutes(5))
              .SetVaryByQuery("page", "limit", "search")
              .Tag("books"));
});

// Pipeline
app.UseOutputCache();

// Pada BookController.cs
[HttpGet]
[OutputCache(PolicyName = "BooksCatalog")]
public async Task<IActionResult> GetAll(...) { ... }

// Evict saat mutasi di BookController (Create/Update/Delete) via IOutputCacheStore
await _outputCacheStore.EvictByTagAsync("books", ct);
```

---

## 4. Structured Logging & OpenTelemetry (Metrics + Distributed Tracing)

Untuk melengkapi `CorrelationMiddleware` (`X-Request-ID`), integrasikan **OpenTelemetry** agar trace dan metrik Kestrel/EF Core/Redis dapat diekspor ke Jaeger, Grafana Tempo, atau OTLP Collector:

```csharp
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("bookism"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddNpgsql()
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddRuntimeInstrumentation()
        .AddOtlpExporter());
```

### Profiling Tools Lokal (.NET 10)
- `dotnet-counters monitor --process-id <PID>`: Pantau GC heap, ThreadPool queue length, dan RPS secara real-time.
- `dotnet-trace collect --process-id <PID>`: Rekam CPU flamegraph untuk mendiagnosis bottleneck.
- `dotnet-dump collect --process-id <PID>`: Analisis memory leak dan object retention.
