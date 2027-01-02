using Shouldly;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Bookism.Api.Common.Filters;
using Bookism.Api.Common.Dto;
using Bookism.Api.Common.Logging;
using Xunit;

namespace Bookism.Tests.Common.Filters;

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
        exceptionContext.ExceptionHandled.ShouldBeTrue();
        var result = exceptionContext.Result as ObjectResult;
        result.ShouldNotBeNull();
        result!.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);

        var error = result.Value as ApiErrorResponse;
        error.ShouldNotBeNull();
        error!.Error.Message.ShouldBe("Terjadi kesalahan internal pada server");
        error.Error.TraceId.ShouldBe("trace-err-999");
        wideEvent.Error.ShouldNotBeNull();
    }
}

