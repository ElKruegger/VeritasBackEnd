using FluentValidation.TestHelper;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Validation;

namespace LuxuryStore.UnitTests.Application.Validation;

public class SaveAddressDtoValidatorTests
{
    private readonly SaveAddressDtoValidator _validator = new();

    private static SaveAddressDto ValidDto() => new()
    {
        RecipientName = "Erick Krug",
        Line1 = "350 Fifth Avenue",
        City = "New York",
        State = "NY",
        PostalCode = "10118",
        Country = "US"
    };

    [Fact]
    public void A_complete_address_passes()
    {
        _validator.TestValidate(ValidDto()).ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData("")]
    [InlineData("XX")]
    [InlineData("us")]           // codes are upper case, as ISO writes them
    [InlineData("United States")]
    public void Only_countries_Veritas_ships_to_are_accepted(string country)
    {
        var dto = ValidDto();
        dto.Country = country;

        _validator.TestValidate(dto).ShouldHaveValidationErrorFor(x => x.Country);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("+1 (212) 736-3100")]
    [InlineData("11 98765-4321")]
    public void The_phone_is_optional_and_accepts_usual_formats(string? phone)
    {
        var dto = ValidDto();
        dto.Phone = phone;

        _validator.TestValidate(dto).ShouldNotHaveValidationErrorFor(x => x.Phone);
    }

    [Theory]
    [InlineData("call me")]
    [InlineData("123")]
    public void A_phone_that_isnt_a_number_is_rejected(string phone)
    {
        var dto = ValidDto();
        dto.Phone = phone;

        _validator.TestValidate(dto).ShouldHaveValidationErrorFor(x => x.Phone);
    }

    [Fact]
    public void Required_lines_cant_be_blank()
    {
        var result = _validator.TestValidate(new SaveAddressDto { Country = "US" });

        result.ShouldHaveValidationErrorFor(x => x.RecipientName);
        result.ShouldHaveValidationErrorFor(x => x.Line1);
        result.ShouldHaveValidationErrorFor(x => x.City);
        result.ShouldHaveValidationErrorFor(x => x.State);
        result.ShouldHaveValidationErrorFor(x => x.PostalCode);
    }
}
