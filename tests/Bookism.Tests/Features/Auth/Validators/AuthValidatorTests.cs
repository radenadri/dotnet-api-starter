using Shouldly;
using Bookism.Api.Features.Auth.Dto;
using Bookism.Api.Features.Auth.Validators;

namespace Bookism.Tests.Features.Auth.Validators;

public class AuthValidatorTests
{
    [Theory]
    [InlineData("", "password123", false)]
    [InlineData("ab", "password123", false)]
    [InlineData("validuser", "12345", false)]
    [InlineData("validuser", "validpassword", true)]
    public void LoginDtoValidator_RulesCheck(string username, string password, bool expectedValid)
    {
        var validator = new LoginDtoValidator();
        var result = validator.Validate(new LoginDto(username, password));
        result.IsValid.ShouldBe(expectedValid);
    }

    [Theory]
    [InlineData("user", "user@example.com", "pass1234", "pass1234", true)]
    [InlineData("user", "invalid-email", "pass1234", "pass1234", false)]
    [InlineData("user", "user@example.com", "pass1234", "mismatch", false)]
    public void RegisterDtoValidator_RulesCheck(string username, string email, string password, string confirm, bool expectedValid)
    {
        var validator = new RegisterDtoValidator();
        var result = validator.Validate(new RegisterDto(username, email, password, confirm));
        result.IsValid.ShouldBe(expectedValid);
    }
}
