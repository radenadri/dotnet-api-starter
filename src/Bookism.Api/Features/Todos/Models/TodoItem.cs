namespace Bookism.Api.Features.Todos.Models;

/// <summary>
/// Domain entity representing a personal task associated with a user.
/// Cross-module ownership is tracked via the opaque UserId identifier without EF navigation coupling.
/// </summary>
public class TodoItem
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public Guid UserId { get; set; }
}
