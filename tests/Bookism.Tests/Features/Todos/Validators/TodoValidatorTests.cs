using Shouldly;
using Bookism.Api.Features.Todos.Dto;
using Bookism.Api.Features.Todos.Validators;

namespace Bookism.Tests.Features.Todos.Validators;

public class TodoValidatorTests
{
    [Fact]
    public void TodoValidator_WhenTitleEmpty_ShouldFail()
    {
        var validator = new TodoCreateDtoValidator();
        var result = validator.Validate(new TodoCreateDto(""));
        result.IsValid.ShouldBeFalse();

        var updateValidator = new TodoUpdateDtoValidator();
        var updateResult = updateValidator.Validate(new TodoUpdateDto("", true));
        updateResult.IsValid.ShouldBeFalse();
    }
}
