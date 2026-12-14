using FluentAssertions;
using Bookism.Modules.Todos.Dto;
using Bookism.Modules.Todos.Validators;

namespace Bookism.Modules.Todos.Tests.Validators;

public class TodoValidatorTests
{
    [Fact]
    public void TodoValidator_WhenTitleEmpty_ShouldFail()
    {
        var validator = new TodoCreateDtoValidator();
        var result = validator.Validate(new TodoCreateDto(""));
        result.IsValid.Should().BeFalse();

        var updateValidator = new TodoUpdateDtoValidator();
        var updateResult = updateValidator.Validate(new TodoUpdateDto("", true));
        updateResult.IsValid.Should().BeFalse();
    }
}
