using BusinessLogic.DTOs.Return;
using FluentValidation;

namespace BusinessLogic.Validators.Return;

/// <summary>Batch 64 — اعتبارسنجی درخواست مرجوعی پیش از هر بررسی دامنه.</summary>
public class CreateReturnRequestDtoValidator : AbstractValidator<CreateReturnRequestDto>
{
    public CreateReturnRequestDtoValidator()
    {
        RuleFor(x => x.OrderSellerGroupId)
            .GreaterThan(0).WithMessage("بستهٔ سفارش معتبر نیست.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("دلیل مرجوعی الزامی است.")
            .MaximumLength(1000).WithMessage("دلیل مرجوعی نباید بیش از ۱۰۰۰ کاراکتر باشد.");

        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("دست‌کم یک قلم برای مرجوعی لازم است.");

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.OrderItemId)
                .GreaterThan(0).WithMessage("شناسهٔ قلم سفارش معتبر نیست.");

            item.RuleFor(i => i.Quantity)
                .GreaterThan(0).WithMessage("مقدار مرجوعی باید بزرگ‌تر از صفر باشد.");
        });
    }
}