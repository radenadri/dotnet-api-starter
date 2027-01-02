namespace Bookism.Api.Features.Books.Models;

/// <summary>
/// Domain entity representing a publishing organization.
/// Maps to table `publishers`.
/// </summary>
public class Publisher
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime? CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Book> Books { get; set; } = new List<Book>();
}

