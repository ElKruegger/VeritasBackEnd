using FluentValidation;
using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;

namespace LuxuryStore.Application.Validation;

public class AddCartItemDtoValidator : AbstractValidator<AddCartItemDto>
{
    public AddCartItemDtoValidator()
    {
        RuleFor(x => x.VariantId).NotEmpty();
        RuleFor(x => x.Quantity).InclusiveBetween(1, CartRules.MaxQuantityPerItem);
    }
}

public class UpdateCartItemDtoValidator : AbstractValidator<UpdateCartItemDto>
{
    public UpdateCartItemDtoValidator()
    {
        // Removing a line is DELETE, not a quantity of 0.
        RuleFor(x => x.Quantity).InclusiveBetween(1, CartRules.MaxQuantityPerItem);
    }
}
