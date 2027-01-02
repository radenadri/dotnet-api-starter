using Shouldly;
using Microsoft.EntityFrameworkCore;
using Bookism.Api.Data;
using Bookism.Api.Common.Health;
using Bookism.Api.Features.Todos.Dto;
using Bookism.Api.Common.Dto;
using Bookism.Api.Features.Todos.Services;
using Bookism.Api.Common.Services;
using Bookism.Api.Common.Middleware;
using Xunit;

namespace Bookism.Tests.Features.Todos.Services;

/// <summary>
/// Unit tests for TodoService write operations using EF Core InMemory database.
/// </summary>
public class TodoServiceTests
{
    private readonly AppDbContext _db;
    private readonly TodoService _service;
    private readonly Guid _userId = Guid.NewGuid();

    public TodoServiceTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _db = new AppDbContext(options);
        _service = new TodoService(_db);
    }

    [Fact]
    public async Task CreateAsync_ShouldPersistTodo()
    {
        // Arrange
        var dto = new TodoCreateDto("Learn Testing");

        // Act
        var result = await _service.CreateAsync(dto, _userId);

        // Assert
        result.ShouldNotBeNull();
        result.Title.ShouldBe("Learn Testing");
        result.IsCompleted.ShouldBeFalse();

        var inDb = await _db.Todos.FirstOrDefaultAsync(t => t.Id == result.Id);
        inDb.ShouldNotBeNull();
        inDb!.UserId.ShouldBe(_userId);
    }

    [Fact]
    public async Task UpdateAsync_WhenFound_ShouldUpdateFields()
    {
        // Arrange
        var created = await _service.CreateAsync(new TodoCreateDto("Original"), _userId);

        // Act
        var updated = await _service.UpdateAsync(created.Id, new TodoUpdateDto("Modified", true), _userId);

        // Assert
        updated.ShouldNotBeNull();
        updated!.Title.ShouldBe("Modified");
        updated.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public async Task UpdateAsync_WhenNotFound_ShouldReturnNull()
    {
        // Act
        var result = await _service.UpdateAsync(999, new TodoUpdateDto("Non-existent", true), _userId);

        // Assert
        result.ShouldBeNull();
    }

    [Fact]
    public async Task DeleteAsync_WhenFound_ShouldRemoveRecord()
    {
        // Arrange
        var created = await _service.CreateAsync(new TodoCreateDto("To Delete"), _userId);

        // Act
        var deleted = await _service.DeleteAsync(created.Id, _userId);

        // Assert
        deleted.ShouldBeTrue();
        (await _db.Todos.AnyAsync(t => t.Id == created.Id)).ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteAsync_WhenNotFound_ShouldReturnFalse()
    {
        // Act
        var deleted = await _service.DeleteAsync(999, _userId);

        // Assert
        deleted.ShouldBeFalse();
    }
}
