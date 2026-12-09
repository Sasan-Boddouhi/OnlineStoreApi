using BusinessLogic.DTOs.Cart;
using FluentValidation;

namespace BusinessLogic.Validators.Cart;

/// <summary>Batch 63 — اعتبارسنجی ورودی پیش‌فاکتور سبد، هم‌سو با <see cref="CheckoutDtoValidator"/>.</summary>
public class CartQuoteRequestValidator : AbstractValidator<CartQuoteRequest>
{
    public CartQuoteRequestValidator()
    {
        RuleFor(x => x.CouponCode)
            .MaximumLength(50).WithMessage("کد تخفیف نباید بیش از ۵۰ کاراکتر باشد.");

        RuleFor(x => x.ShippingMethodId)
            .GreaterThan(0).When(x => x.ShippingMethodId.HasValue)
            .WithMessage("شناسهٔ روش ارسال معتبر نیست.");
    }
}
