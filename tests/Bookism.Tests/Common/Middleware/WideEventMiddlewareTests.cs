using Shouldly;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Bookism.Api.Common.Logging;
using Bookism.Api.Common.Middleware;
using Bookism.Api.Common.Options;

namespace Bookism.Tests.Common.Middleware;

public class WideEventMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_SuccessfulRequest_EmitsSingleInformationWideEvent()
    {
        var loggerMock = new Mock<ILogger>();
        var loggerFactoryMock = new Mock<ILoggerFactory>();
        loggerFactoryMock.Setup(f => f.CreateLogger("Bookism.Canonical")).Returns(loggerMock.Object);

        var metadata = Microsoft.Extensions.Options.Options.Create(new ServiceMetadataOptions
        {
            ServiceName = "bookism",
            Version = "1.0.0",
            Environment = "Test",
            CommitHash = "abc1234"
        });

        var wideEvent = new WideEventContext();
        var middleware = new WideEventMiddleware(ctx =>
        {
            wideEvent.SetBusiness("book.id", 42);
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        }, loggerFactoryMock.Object, metadata);

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = "GET";
        httpContext.Request.Path = "/api/books/42";

        await middleware.InvokeAsync(httpContext, wideEvent);

        wideEvent.Business.ShouldContainKey("book.id");
        wideEvent.Business["book.id"].ShouldBe(42);
        loggerMock.Verify(
            x => x.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task InvokeAsync_UnhandledException_EmitsSingleErrorWideEventAndRethrows()
    {
        var loggerMock = new Mock<ILogger>();
        var loggerFactoryMock = new Mock<ILoggerFactory>();
        loggerFactoryMock.Setup(f => f.CreateLogger("Bookism.Canonical")).Returns(loggerMock.Object);

        var metadata = Microsoft.Extensions.Options.Options.Create(new ServiceMetadataOptions());
        var wideEvent = new WideEventContext();
        var middleware = new WideEventMiddleware(
            _ => throw new InvalidOperationException("DB down"),
            loggerFactoryMock.Object,
            metadata);

        var httpContext = new DefaultHttpContext();

        Func<Task> act = () => middleware.InvokeAsync(httpContext, wideEvent);

        await Should.ThrowAsync<InvalidOperationException>(act);
        wideEvent.Error.ShouldNotBeNull();
        loggerMock.Verify(
            x => x.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<InvalidOperationException>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }
}
