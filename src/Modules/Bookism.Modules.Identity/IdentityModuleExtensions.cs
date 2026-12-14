using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Bookism.Modules.Identity.Data;
using Bookism.Modules.Identity.Options;
using Bookism.Modules.Identity.Services;
using Bookism.Modules.Identity.Validators;
using Bookism.Shared.Health;

namespace Bookism.Modules.Identity;

/// <summary>
/// Composition root installer for the Identity bounded context.
/// </summary>
public static class IdentityModuleExtensions
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<IdentityDbContext>(opt =>
            opt.UseNpgsql(configuration.GetConnectionString("DefaultConnection"))
               .UseSnakeCaseNamingConvention());

        services.AddScoped<IDatabaseHealthCheck>(sp => sp.GetRequiredService<IdentityDbContext>());
        services.AddScoped<IAuthService, AuthService>();
        services.AddValidatorsFromAssemblyContaining<LoginDtoValidator>();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .PostConfigure(opt =>
            {
                if (string.IsNullOrWhiteSpace(opt.Key))
                    opt.Key = configuration["JWT_KEY"] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(opt.Issuer))
                    opt.Issuer = configuration["JWT_ISSUER"] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(opt.Audience))
                    opt.Audience = configuration["JWT_AUDIENCE"] ?? string.Empty;
            })
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((opt, jwtOpts) =>
            {
                var jwt = jwtOpts.Value;
                opt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key))
                };

                opt.Events = new JwtBearerEvents
                {
                    OnMessageReceived = ctx =>
                    {
                        if (ctx.Request.Cookies.TryGetValue("jwt", out var token))
                        {
                            ctx.Token = token;
                        }
                        return Task.CompletedTask;
                    }
                };
            });

        return services;
    }
}
