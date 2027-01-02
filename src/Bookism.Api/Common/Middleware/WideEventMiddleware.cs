using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Bookism.Api.Common.Logging;
using Bookism.Api.Common.Options;

namespace Bookism.Api.Common.Middleware;

/// <summary>
/// Emits exactly one canonical wide event (JSON log line) per HTTP request in a finally block,
/// consolidating timing, HTTP metadata, user identity, environment info, and business context.
/// </summary>
public sealed class WideEventMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger _logger;
    private readonly ServiceMetadataOptions _metadata;

    public WideEventMiddleware(
        RequestDelegate next,
        ILoggerFactory loggerFactory,
        IOptions<ServiceMetadataOptions> metadata)
    {
        _next = next;
        _logger = loggerFactory.CreateLogger("Bookism.Canonical");
        _metadata = metadata.Value;
    }

    /// <summary>
    /// Wraps downstream middleware execution to measure duration and emit a single canonical log line.
    /// </summary>
    public async Task InvokeAsync(HttpContext context, IWideEventContext wideEvent)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        Exception? unhandledException = null;

        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            unhandledException = ex;
            wideEvent.SetError(ex);
            throw;
        }
        finally
        {
            var durationMs = Math.Round(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, 2);
            var statusCode = unhandledException != null && context.Response.StatusCode < 500
                ? StatusCodes.Status500InternalServerError
                : context.Response.StatusCode;

            var outcome = statusCode >= 500
                ? "error"
                : statusCode >= 400
                    ? "client_error"
                    : "success";

            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var userRole = context.User.FindFirstValue(ClaimTypes.Role);

            var canonicalEvent = new Dictionary<string, object?>
            {
                ["timestamp"] = DateTime.UtcNow.ToString("o"),
                ["request_id"] = CorrelationMiddleware.GetTraceId(context),
                ["method"] = context.Request.Method,
                ["path"] = context.Request.Path.Value,
                ["status_code"] = statusCode,
                ["outcome"] = outcome,
                ["duration_ms"] = durationMs,
                ["client_ip"] = context.Connection.RemoteIpAddress?.ToString(),
                ["service"] = new
                {
                    name = _metadata.ServiceName,
                    version = _metadata.Version,
                    environment = _metadata.Environment,
                    commit_hash = _metadata.CommitHash,
                    region = _metadata.Region,
                    instance_id = _metadata.InstanceId
                },
                ["user"] = userId is null ? null : new
                {
                    id = userId,
                    role = userRole
                },
                ["business"] = wideEvent.Business.Count > 0 ? wideEvent.Business : null,
                ["error"] = wideEvent.Error
            };

            if (statusCode >= 500 || unhandledException != null)
            {
                _logger.LogError(unhandledException, "{@WideEvent}", canonicalEvent);
            }
            else
            {
                _logger.LogInformation("{@WideEvent}", canonicalEvent);
            }
        }
    }
}
