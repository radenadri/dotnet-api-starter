using System.Globalization;
using System.Text;
using System.Threading.RateLimiting;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Formatting.Compact;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;
using Bookism.Api.Common.Dto;
using Bookism.Api.Common.Filters;
using Bookism.Api.Common.Logging;
using Bookism.Api.Common.Middleware;
using Bookism.Api.Common.Options;
using Bookism.Api.Common.Services;
using Bookism.Api.Data;
using Bookism.Api.Features.Auth.Options;
using Bookism.Api.Features.Auth.Services;
using Bookism.Api.Features.Books.Services;
using Bookism.Api.Features.Todos.Services;

var builder = WebApplication.CreateBuilder(args);

// Single structured JSON logger backed by Serilog (WideEventMiddleware emits 1 canonical event/request)
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(new CompactJsonFormatter())
    .CreateLogger();

builder.Host.UseSerilog();

// OpenTelemetry (Traces & Metrics; OTLP exporter enabled when OTEL_EXPORTER_OTLP_ENDPOINT is set)
var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("bookism"))
    .WithTracing(tracing =>
    {
        tracing.AddAspNetCoreInstrumentation()
               .AddHttpClientInstrumentation();

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            tracing.AddOtlpExporter();
        }
    })
    .WithMetrics(metrics =>
    {
        metrics.AddAspNetCoreInstrumentation()
               .AddHttpClientInstrumentation();

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            metrics.AddOtlpExporter();
        }
    });

// Standard resilience handler for all outgoing HttpClient instances (Polly v8 transitive, no OSMF fee)
builder.Services.ConfigureHttpClientDefaults(http =>
{
    http.AddStandardResilienceHandler();
});

// Environment characteristics & Wide Event accumulator
builder.Services.Configure<ServiceMetadataOptions>(opt =>
{
    builder.Configuration.GetSection(ServiceMetadataOptions.SectionName).Bind(opt);
    opt.Environment = builder.Environment.EnvironmentName;
    opt.CommitHash = builder.Configuration["GIT_COMMIT_SHA"] ?? opt.CommitHash;
    opt.Region = builder.Configuration["DEPLOYMENT_REGION"] ?? opt.Region;
    opt.Version = builder.Configuration["SERVICE_VERSION"] ?? opt.Version;
});
builder.Services.AddScoped<IWideEventContext, WideEventContext>();

// Shared Infrastructure: Redis Distributed Cache
var redisConnectionStr = builder.Configuration.GetConnectionString("Redis");

builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var config = ConfigurationOptions.Parse(redisConnectionStr!);
    config.AbortOnConnectFail = false;
    config.ConnectTimeout = 3000;
    return ConnectionMultiplexer.Connect(config);
});

builder.Services.AddStackExchangeRedisCache(opt =>
{
    opt.Configuration = redisConnectionStr;
    opt.InstanceName = "bookism:";
});

// FusionCache (L1 Memory + L2 Redis, cache stampede protection & fail-safe mode)
builder.Services.AddFusionCache()
    .WithSystemTextJsonSerializer()
    .WithRegisteredDistributedCache()
    .WithDefaultEntryOptions(new FusionCacheEntryOptions
    {
        Duration = TimeSpan.FromMinutes(5),
        IsFailSafeEnabled = true,
        FailSafeMaxDuration = TimeSpan.FromHours(1),
        FailSafeThrottleDuration = TimeSpan.FromSeconds(30)
    });

builder.Services.AddSingleton<ICacheService, CacheService>();

// Database (single AppDbContext)
builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"))
       .UseSnakeCaseNamingConvention());

// Feature Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IBookService, BookService>();
builder.Services.AddScoped<ITodoService, TodoService>();

// FluentValidation (scan Bookism.Api assembly)
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

// JWT Options & Authentication
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .PostConfigure(opt =>
    {
        if (string.IsNullOrWhiteSpace(opt.Key))
            opt.Key = builder.Configuration["JWT_KEY"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(opt.Issuer))
            opt.Issuer = builder.Configuration["JWT_ISSUER"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(opt.Audience))
            opt.Audience = builder.Configuration["JWT_AUDIENCE"] ?? string.Empty;
    })
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((opt, jwtOpts) =>
    {
        var jwt = jwtOpts.Value;
        opt.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key))
        };

        opt.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                if (ctx.Request.Cookies.TryGetValue("jwt", out var token))
                {
                    ctx.Token = token;
                }
                return Task.CompletedTask;
            }
        };
    });

// FluentValidation
builder.Services.AddFluentValidationAutoValidation();

// Built-in Rate Limiter (Protects auth and public endpoints against brute force/DoS)
builder.Services.AddRateLimiter(opt =>
{
    opt.AddFixedWindowLimiter("auth-policy", policy =>
    {
        policy.PermitLimit = 10;
        policy.Window = TimeSpan.FromMinutes(1);
        policy.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        policy.QueueLimit = 0;
    });

    opt.AddFixedWindowLimiter("public-policy", policy =>
    {
        policy.PermitLimit = 60;
        policy.Window = TimeSpan.FromMinutes(1);
        policy.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        policy.QueueLimit = 5;
    });

    opt.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((long)Math.Ceiling(retryAfter.TotalSeconds)).ToString(NumberFormatInfo.InvariantInfo);
        }

        var traceId = CorrelationMiddleware.GetTraceId(context.HttpContext);
        var errorResponse = new ApiErrorResponse(new ApiErrorDetail(
            Message: "Terlalu banyak permintaan (Rate limit exceeded). Silakan coba lagi nanti.",
            TraceId: traceId
        ));

        await context.HttpContext.Response.WriteAsJsonAsync(errorResponse, cancellationToken);
    };
});

builder.Services.AddAuthorization();

// Controllers configuration with global Exception Filter
builder.Services.AddControllers(opt =>
{
    opt.Filters.Add<ApiExceptionFilter>();
});

// Configure standardized 422 Unprocessable Entity response for model validation failures
builder.Services.Configure<ApiBehaviorOptions>(opt =>
{
    opt.InvalidModelStateResponseFactory = context =>
    {
        var traceId = CorrelationMiddleware.GetTraceId(context.HttpContext);
        var details = context.ModelState
            .Where(e => e.Value?.Errors.Count > 0)
            .SelectMany(kvp => kvp.Value!.Errors.Select(err => new ValidationErrorDetail(
                Field: System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(kvp.Key),
                Issue: string.IsNullOrWhiteSpace(err.ErrorMessage) ? "Field tidak valid" : err.ErrorMessage
            )))
            .ToList();

        var errorResponse = new ApiErrorResponse(new ApiErrorDetail(
            Message: "Validasi data gagal",
            TraceId: traceId,
            Details: details
        ));

        return new UnprocessableEntityObjectResult(errorResponse);
    };
});

// Built-in OpenAPI 3.1 document generator (paired with Scalar UI in Development)
builder.Services.AddOpenApi();

// CORS credentials support
builder.Services.AddCors(opt =>
{
    opt.AddPolicy("DefaultCors", policy =>
    {
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

app.UseMiddleware<CorrelationMiddleware>();
app.UseMiddleware<WideEventMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseCors("DefaultCors");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

await app.RunAsync();
