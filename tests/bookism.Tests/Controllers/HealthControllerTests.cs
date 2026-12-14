using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using StackExchange.Redis;
using Bookism.Api.Controllers;
using Bookism.Modules.Identity.Controllers;
using Bookism.Modules.Catalog.Controllers;
using Bookism.Modules.Todos.Controllers;
using Bookism.Shared.Filters;
using Bookism.Modules.Identity.Data;
using Bookism.Modules.Catalog.Data;
using Bookism.Modules.Todos.Data;
using Bookism.Shared.Health;
using Bookism.Modules.Identity.Dto;
using Bookism.Modules.Catalog.Dto;
using Bookism.Modules.Todos.Dto;
using Bookism.Shared.Dto;
using Xunit;

namespace bookism.Tests.Controllers;

/// <summary>
/// Unit tests for HealthController covering liveness, readiness, startup, and dependencies probes.
/// </summary>
public class HealthControllerTests
{
    private readonly IdentityDbContext _dbContext;

    public HealthControllerTests()
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new IdentityDbContext(options);
    }

    [Fact]
    public void GetLive_ShouldReturnOkWithUpStatus()
    {
        // Arrange
        var controller = new HealthController(_dbContext);

        // Act
        var result = controller.GetLive() as OkObjectResult;

        // Assert
        result.Should().NotBeNull();
        result!.StatusCode.Should().Be(StatusCodes.Status200OK);
        var health = result.Value as HealthResponse;
        health.Should().NotBeNull();
        health!.Status.Should().Be("UP");
        health.Checks.Should().BeEmpty();
    }

    [Fact]
    public void GetStartup_ShouldReturnOkWithUpStatus()
    {
        // Arrange
        var controller = new HealthController(_dbContext);

        // Act
        var result = controller.GetStartup() as OkObjectResult;

        // Assert
        result.Should().NotBeNull();
        result!.StatusCode.Should().Be(StatusCodes.Status200OK);
        var health = result.Value as HealthResponse;
        health.Should().NotBeNull();
        health!.Status.Should().Be("UP");
    }

    [Fact]
    public async Task GetReady_WhenDbHealthyAndRedisHealthy_ShouldReturn200()
    {
        // Arrange
        var mockRedis = new Mock<IConnectionMultiplexer>();
        var mockDb = new Mock<IDatabase>();
        mockRedis.Setup(r => r.IsConnected).Returns(true);
        mockRedis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(mockDb.Object);
        mockDb.Setup(d => d.PingAsync(It.IsAny<CommandFlags>())).ReturnsAsync(TimeSpan.FromMilliseconds(5));

        var controller = new HealthController(_dbContext, mockRedis.Object);

        // Act
        var result = await controller.GetReady() as ObjectResult;

        // Assert
        result.Should().NotBeNull();
        result!.StatusCode.Should().Be(StatusCodes.Status200OK);
        var response = result.Value as HealthResponse;
        response!.Status.Should().Be("UP");
        response.Checks["database"].Should().Be("UP");
        response.Checks["redis"].Should().Be("UP");
    }

    [Fact]
    public async Task GetReady_WhenDbHealthyAndRedisFails_ShouldReturn206Degraded()
    {
        // Arrange
        var mockRedis = new Mock<IConnectionMultiplexer>();
        mockRedis.Setup(r => r.IsConnected).Returns(false);

        var controller = new HealthController(_dbContext, mockRedis.Object);

        // Act
        var result = await controller.GetReady() as ObjectResult;

        // Assert
        result.Should().NotBeNull();
        result!.StatusCode.Should().Be(StatusCodes.Status206PartialContent);
        var response = result.Value as HealthResponse;
        response!.Status.Should().Be("DEGRADED");
        response.Checks["database"].Should().Be("UP");
        response.Checks["redis"].Should().Be("DEGRADED");
    }

    [Fact]
    public async Task GetDependencies_WhenBothHealthy_ShouldReturn200()
    {
        // Arrange
        var mockRedis = new Mock<IConnectionMultiplexer>();
        var mockDb = new Mock<IDatabase>();
        mockRedis.Setup(r => r.IsConnected).Returns(true);
        mockRedis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(mockDb.Object);
        mockDb.Setup(d => d.PingAsync(It.IsAny<CommandFlags>())).ReturnsAsync(TimeSpan.FromMilliseconds(5));

        var controller = new HealthController(_dbContext, mockRedis.Object);

        // Act
        var result = await controller.GetDependencies() as ObjectResult;

        // Assert
        result.Should().NotBeNull();
        result!.StatusCode.Should().Be(StatusCodes.Status200OK);
        var response = result.Value as HealthResponse;
        response!.Status.Should().Be("UP");
    }

    [Fact]
    public async Task GetDependencies_WhenRedisDegraded_ShouldReturn206()
    {
        // Arrange
        var mockRedis = new Mock<IConnectionMultiplexer>();
        mockRedis.Setup(r => r.IsConnected).Returns(false);

        var controller = new HealthController(_dbContext, mockRedis.Object);

        // Act
        var result = await controller.GetDependencies() as ObjectResult;

        // Assert
        result.Should().NotBeNull();
        result!.StatusCode.Should().Be(StatusCodes.Status206PartialContent);
        var response = result.Value as HealthResponse;
        response!.Status.Should().Be("DEGRADED");
    }
}
