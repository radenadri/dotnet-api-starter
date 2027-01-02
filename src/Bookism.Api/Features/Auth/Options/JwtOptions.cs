using System.ComponentModel.DataAnnotations;

namespace Bookism.Api.Features.Auth.Options;

/// <summary>
/// Strongly-typed JWT authentication configuration bound from the "Jwt" section
/// (with flat environment variable fallback: JWT_KEY, JWT_ISSUER, JWT_AUDIENCE).
/// Validated at startup via <c>ValidateDataAnnotations().ValidateOnStart()</c>.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required(ErrorMessage = "Jwt:Key (or JWT_KEY) is required.")]
    [MinLength(32, ErrorMessage = "Jwt:Key must be at least 32 characters for HS256.")]
    public string Key { get; set; } = string.Empty;

    [Required(ErrorMessage = "Jwt:Issuer (or JWT_ISSUER) is required.")]
    public string Issuer { get; set; } = string.Empty;

    [Required(ErrorMessage = "Jwt:Audience (or JWT_AUDIENCE) is required.")]
    public string Audience { get; set; } = string.Empty;
}
