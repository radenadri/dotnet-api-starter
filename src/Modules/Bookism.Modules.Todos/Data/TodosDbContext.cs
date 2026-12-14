using Microsoft.EntityFrameworkCore;
using Bookism.Modules.Todos.Models;

namespace Bookism.Modules.Todos.Data;

/// <summary>
/// Bounded-context DbContext for the Todos module managing personal user tasks.
/// Maps to the existing PostgreSQL "todos" table using snake_case conventions.
/// </summary>
public class TodosDbContext : DbContext
{
    public TodosDbContext(DbContextOptions<TodosDbContext> options) : base(options) { }

    public DbSet<TodoItem> Todos => Set<TodoItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<TodoItem>(entity =>
        {
            entity.ToTable("todos");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Title).IsRequired().HasMaxLength(50);
            entity.Property(t => t.IsCompleted).IsRequired();
            entity.Property(t => t.UserId).IsRequired();
        });
    }
}
