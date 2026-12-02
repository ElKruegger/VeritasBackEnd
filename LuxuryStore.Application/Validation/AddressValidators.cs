using FluentValidation;
using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;

namespace LuxuryStore.Application.Validation;

public class SaveAddressDtoValidator : AbstractValidator<SaveAddressDto>
{
    public SaveAddressDtoValidator()
    {
        // Lengths match AddressConfiguration (the database columns).
        RuleFor(x => x.RecipientName).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Line1).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Line2).MaximumLength(200);
        RuleFor(x => x.City).NotEmpty().MaximumLength(100);
        RuleFor(x => x.State).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PostalCode).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Country)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(code => CheckoutRules.ShippingCountries.ContainsKey(code))
            .WithMessage("Véritas doesn't ship to this country yet.");
        RuleFor(x => x.Phone)
            .MaximumLength(30)
            .Matches(@"^\+?[0-9 ()\-.]{6,30}$")
            .When(x => !string.IsNullOrWhiteSpace(x.Phone))
            .WithMessage("Enter a phone number with digits only (and +, spaces, dashes or brackets).");
    }
}
