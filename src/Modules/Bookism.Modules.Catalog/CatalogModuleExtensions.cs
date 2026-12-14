using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Bookism.Modules.Catalog.Data;
using Bookism.Modules.Catalog.Services;
using Bookism.Modules.Catalog.Validators;

namespace Bookism.Modules.Catalog;

/// <summary>
/// Composition root installer for the Catalog bounded context.
/// </summary>
public static class CatalogModuleExtensions
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<CatalogDbContext>(opt =>
            opt.UseNpgsql(configuration.GetConnectionString("DefaultConnection"))
               .UseSnakeCaseNamingConvention());

        services.AddScoped<IBookService, BookService>();
        services.AddValidatorsFromAssemblyContaining<BookCreateDtoValidator>();

        return services;
    }
}
