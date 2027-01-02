using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Bookism.Api.Common.Dto;
using Bookism.Api.Common.Logging;
using Bookism.Api.Common.Middleware;

namespace Bookism.Api.Common.Filters;

/// <summary>
/// Catches unhandled exceptions escaping controller action boundaries to guarantee
/// that consumers receive sanitized, standardized 500 error envelopes without exposing internal state.
/// </summary>
public class ApiExceptionFilter : IExceptionFilter
{
    private readonly IWideEventContext _wideEvent;

    public ApiExceptionFilter(IWideEventContext wideEvent)
    {
        _wideEvent = wideEvent;
    }

    public void OnException(ExceptionContext context)
    {
        var traceId = CorrelationMiddleware.GetTraceId(context.HttpContext);

        _wideEvent.SetError(context.Exception);

        var errorResponse = new ApiErrorResponse(new ApiErrorDetail(
            Message: "Terjadi kesalahan internal pada server",
            TraceId: traceId
        ));

        context.Result = new ObjectResult(errorResponse)
        {
            StatusCode = StatusCodes.Status500InternalServerError
        };

        context.ExceptionHandled = true;
    }
}
