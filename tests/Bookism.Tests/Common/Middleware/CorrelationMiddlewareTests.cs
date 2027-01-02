using Shouldly;
using Microsoft.AspNetCore.Http;
using Bookism.Api.Common.Services;
using Bookism.Api.Common.Middleware;
using Xunit;

namespace Bookism.Tests.Common.Middleware;

/// <summary>
/// Unit tests for CorrelationMiddleware verifying X-Request-ID propagation.
/// </summary>
public class CorrelationMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_WhenHeaderMissing_ShouldGenerateNewTraceId()
    {
        // Arrange
        var context = new DefaultHttpContext();
        RequestDelegate next = (ctx) => Task.CompletedTask;
        var middleware = new CorrelationMiddleware(next);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        context.Items[CorrelationMiddleware.ItemKey].ShouldNotBeNull();
        var traceId = CorrelationMiddleware.GetTraceId(context);
        Guid.TryParse(traceId, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task InvokeAsync_WhenHeaderPresent_ShouldPropagateTraceId()
    {
        // Arrange
        var context = new DefaultHttpContext();
        const string customId = "custom-correlation-12345";
        context.Request.Headers[CorrelationMiddleware.HeaderKey] = customId;

        RequestDelegate next = (ctx) => Task.CompletedTask;
        var middleware = new CorrelationMiddleware(next);

        // Act
        await middleware.InvokeAsync(context);

        // Assert
        context.Items[CorrelationMiddleware.ItemKey].ShouldBe(customId);
        CorrelationMiddleware.GetTraceId(context).ShouldBe(customId);
    }
}

