using FluentAssertions;
using Bookism.Modules.Catalog.Dto;
using Bookism.Modules.Catalog.Validators;

namespace Bookism.Modules.Catalog.Tests.Validators;

public class BookValidatorTests
{
    [Fact]
    public void BookValidator_WhenRatingOutOfRange_ShouldFail()
    {
        var validator = new BookCreateDtoValidator();
        var result = validator.Validate(new BookCreateDto("Book", null, null, null, null, null, 100, 2020, 6.0m, null, null, null, null, null, null, null));
        result.IsValid.Should().BeFalse();

        var updateValidator = new BookUpdateDtoValidator();
        var updateResult = updateValidator.Validate(new BookUpdateDto("Book", null, null, null, null, null, 100, 2020, 6.0m, null, null, null, null, null, null, null));
        updateResult.IsValid.Should().BeFalse();

        var validUpdate = updateValidator.Validate(new BookUpdateDto("Valid Book", null, null, null, null, null, 100, 2020, 4.5m, null, null, null, null, null, null, null));
        validUpdate.IsValid.Should().BeTrue();
    }
}
