using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Bookism.Shared.Filters;
using Bookism.Shared.Dto;
using Bookism.Shared.Logging;
using Xunit;

namespace Bookism.Shared.Tests.Filters;

/// <summary>
/// Unit tests for ApiExceptionFilter verifying sanitized 500 error envelopes.
/// </summary>
public class ApiExceptionFilterTests
{
    [Fact]
    public void OnException_ShouldFormat500ApiErrorResponse()
    {
        // Arrange
        var wideEvent = new WideEventContext();
        var filter = new ApiExceptionFilter(wideEvent);
        var httpContext = new DefaultHttpContext();
        httpContext.Items["TraceId"] = "trace-err-999";

        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var exceptionContext = new ExceptionContext(actionContext, new List<IFilterMetadata>())
        {
            Exception = new InvalidOperationException("Sensitive DB error query failed")
        };

        // Act
        filter.OnException(exceptionContext);

        // Assert
        exceptionContext.ExceptionHandled.Should().BeTrue();
        var result = exceptionContext.Result as ObjectResult;
        result.Should().NotBeNull();
        result!.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);

        var error = result.Value as ApiErrorResponse;
        error.Should().NotBeNull();
        error!.Error.Message.Should().Be("Terjadi kesalahan internal pada server");
        error.Error.TraceId.Should().Be("trace-err-999");
        wideEvent.Error.Should().NotBeNull();
    }
}

