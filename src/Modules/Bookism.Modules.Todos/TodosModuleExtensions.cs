using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Bookism.Modules.Todos.Data;
using Bookism.Modules.Todos.Services;
using Bookism.Modules.Todos.Validators;

namespace Bookism.Modules.Todos;

/// <summary>
/// Composition root installer for the Todos bounded context.
/// </summary>
public static class TodosModuleExtensions
{
    public static IServiceCollection AddTodosModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<TodosDbContext>(opt =>
            opt.UseNpgsql(configuration.GetConnectionString("DefaultConnection"))
               .UseSnakeCaseNamingConvention());

        services.AddScoped<ITodoService, TodoService>();
        services.AddValidatorsFromAssemblyContaining<TodoCreateDtoValidator>();

        return services;
    }
}
