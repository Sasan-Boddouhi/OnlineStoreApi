using BusinessLogic.DTOs.ProxyOrder;
using FluentValidation;

namespace BusinessLogic.Validators.ProxyOrder;

public sealed class ProxyQuoteRequestValidator : AbstractValidator<ProxyQuoteRequest>
{
    public ProxyQuoteRequestValidator()
    {
        RuleFor(x => x.CurrencyCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.UnitForeignPrice).GreaterThan(0m).LessThanOrEqualTo(1_000_000m);
        RuleFor(x => x.Quantity).InclusiveBetween(1, 50);
        RuleFor(x => x.EstimatedWeightGrams).InclusiveBetween(50, 50_000);
    }
}

public sealed class CreateProxyOrderDtoValidator : AbstractValidator<CreateProxyOrderDto>
{
    public CreateProxyOrderDtoValidator()
    {
        RuleFor(x => x.ProductUrl).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.CurrencyCode).NotEmpty().MaximumLength(10);
        RuleFor(x => x.UnitForeignPrice).GreaterThan(0m).LessThanOrEqualTo(1_000_000m);
        RuleFor(x => x.Quantity).InclusiveBetween(1, 50);
        RuleFor(x => x.EstimatedWeightGrams).InclusiveBetween(50, 50_000);
        RuleFor(x => x.ProductTitle).MaximumLength(250);
        RuleFor(x => x.SelectedSize).MaximumLength(80);
        RuleFor(x => x.SelectedColor).MaximumLength(80);
        RuleFor(x => x.CustomerNotes).MaximumLength(1000);
    }
}