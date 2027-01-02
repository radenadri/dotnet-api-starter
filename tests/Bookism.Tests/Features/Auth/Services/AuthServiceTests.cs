using Shouldly;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Bookism.Api.Data;
using Bookism.Api.Common.Health;
using Bookism.Api.Features.Auth.Dto;
using Bookism.Api.Common.Dto;
using Bookism.Api.Features.Auth.Models;
using Bookism.Api.Features.Auth.Options;
using Bookism.Api.Features.Auth.Services;
using Bookism.Api.Common.Services;
using Bookism.Api.Common.Middleware;
using Xunit;

namespace Bookism.Tests.Features.Auth.Services;

/// <summary>
/// Unit tests for AuthService covering registration, caching, and session invalidation.
/// </summary>
public class AuthServiceTests
{
    private readonly AppDbContext _db;
    private readonly IOptions<JwtOptions> _jwtOptions;
    private readonly Mock<ICacheService> _cacheMock;
    private readonly AuthService _service;

    public AuthServiceTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);
        _jwtOptions = Microsoft.Extensions.Options.Options.Create(new JwtOptions
        {
            Key = "very_secret_key_1234567890_test_key_12345",
            Issuer = "BookshelfAPI",
            Audience = "BookshelfClient"
        });

        _cacheMock = new Mock<ICacheService>();
        _service = new AuthService(_db, _jwtOptions, _cacheMock.Object);
    }

    [Fact]
    public async Task RegisterAsync_WhenNewUser_ShouldPersistUser()
    {
        // Arrange
        var dto = new RegisterDto("unique_user", "unique@example.com", "Secret123!", "Secret123!");

        // Act
        var (success, errorMessage) = await _service.RegisterAsync(dto);

        // Assert
        success.ShouldBeTrue();
        errorMessage.ShouldBeEmpty();

        var inDb = await _db.Users.FirstOrDefaultAsync(u => u.Username == "unique_user");
        inDb.ShouldNotBeNull();
        inDb!.Email.ShouldBe("unique@example.com");
        inDb.Role.ShouldBe("user");
        BCrypt.Net.BCrypt.Verify("Secret123!", inDb.PasswordHash).ShouldBeTrue();
    }

    [Fact]
    public async Task RegisterAsync_WhenUsernameAlreadyExists_ShouldReturnError()
    {
        // Arrange
        var user = new User { Username = "existing_user", Email = "old@example.com" };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        var dto = new RegisterDto("existing_user", "new@example.com", "Pass123!", "Pass123!");

        // Act
        var (success, errorMessage) = await _service.RegisterAsync(dto);

        // Assert
        success.ShouldBeFalse();
        errorMessage.ShouldBe("Username atau Email sudah digunakan");
    }

    [Fact]
    public async Task GetCurrentUserAsync_WhenCached_ShouldReturnFromCacheWithoutDb()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var cached = new UserProfileDto(userId, "cached_user", "c@example.com", "user", true, DateTime.UtcNow);
        _cacheMock
            .Setup(c => c.GetAsync<UserProfileDto>($"users:{userId}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(cached);

        // Act
        var result = await _service.GetCurrentUserAsync(userId);

        // Assert
        result.ShouldBe(cached);
    }

    [Fact]
    public async Task InvalidateUserSessionAsync_ShouldCallCacheRemove()
    {
        // Arrange
        var userId = Guid.NewGuid();

        // Act
        await _service.InvalidateUserSessionAsync(userId);

        // Assert
        _cacheMock.Verify(c => c.RemoveAsync($"users:{userId}", It.IsAny<CancellationToken>()), Times.Once);
    }
}

