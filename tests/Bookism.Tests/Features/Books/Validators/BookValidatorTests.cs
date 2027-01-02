using Shouldly;
using Bookism.Api.Features.Books.Dto;
using Bookism.Api.Features.Books.Validators;

namespace Bookism.Tests.Features.Books.Validators;

public class BookValidatorTests
{
    [Fact]
    public void BookValidator_WhenRatingOutOfRange_ShouldFail()
    {
        var validator = new BookCreateDtoValidator();
        var result = validator.Validate(new BookCreateDto("Book", null, null, null, null, null, 100, 2020, 6.0m, null, null, null, null, null, null, null));
        result.IsValid.ShouldBeFalse();

        var updateValidator = new BookUpdateDtoValidator();
        var updateResult = updateValidator.Validate(new BookUpdateDto("Book", null, null, null, null, null, 100, 2020, 6.0m, null, null, null, null, null, null, null));
        updateResult.IsValid.ShouldBeFalse();

        var validUpdate = updateValidator.Validate(new BookUpdateDto("Valid Book", null, null, null, null, null, 100, 2020, 4.5m, null, null, null, null, null, null, null));
        validUpdate.IsValid.ShouldBeTrue();
    }
}
