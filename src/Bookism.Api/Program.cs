using System.Globalization;
using System.Threading.RateLimiting;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi;
using StackExchange.Redis;
using Bookism.Modules.Catalog;
using Bookism.Modules.Identity;
using Bookism.Modules.Todos;
using Bookism.Shared.Dto;
using Bookism.Shared.Filters;
using Bookism.Shared.Logging;
using Bookism.Shared.Middleware;
using Bookism.Shared.Options;
using Bookism.Shared.Services;

var builder = WebApplication.CreateBuilder(args);

// Single structured JSON logger for production observability
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(opt =>
{
    opt.IncludeScopes = false;
    opt.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    opt.UseUtcTimestamp = true;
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

builder.Services.AddSingleton<ICacheService, CacheService>();

// Modular Monolith Bounded Contexts
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddCatalogModule(builder.Configuration);
builder.Services.AddTodosModule(builder.Configuration);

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

// Controllers configuration with global Exception Filter and explicit module assembly discovery
builder.Services.AddControllers(opt =>
{
    opt.Filters.Add<ApiExceptionFilter>();
})
.AddApplicationPart(typeof(IdentityModuleExtensions).Assembly)
.AddApplicationPart(typeof(CatalogModuleExtensions).Assembly)
.AddApplicationPart(typeof(TodosModuleExtensions).Assembly);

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

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Bookism API", Version = "v1" });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Format: 'Bearer {token}' or via HttpOnly cookie.",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });

    c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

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
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("DefaultCors");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

await app.RunAsync();
