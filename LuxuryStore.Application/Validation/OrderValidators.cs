using FluentValidation;
using LuxuryStore.Application.DTOs;

namespace LuxuryStore.Application.Validation;

public class StartCheckoutDtoValidator : AbstractValidator<StartCheckoutDto>
{
    public StartCheckoutDtoValidator()
    {
        RuleFor(x => x.AddressId).NotEmpty().WithMessage("Choose where to ship your order.");
    }
}

public class OrderQueryParamsValidator : AbstractValidator<OrderQueryParams>
{
    public OrderQueryParamsValidator()
    {
        RuleFor(x => x.PageNumber).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 50);
    }
}
