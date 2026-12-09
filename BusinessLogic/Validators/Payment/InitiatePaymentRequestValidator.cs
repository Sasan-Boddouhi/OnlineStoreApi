using BusinessLogic.DTOs.Payment;
using FluentValidation;

namespace BusinessLogic.Validators.Payment;

public class InitiatePaymentRequestValidator : AbstractValidator<InitiatePaymentRequest>
{
    public InitiatePaymentRequestValidator()
    {
        RuleFor(x => x.OrderId)
            .GreaterThan(0).WithMessage("شناسه سفارش باید بزرگتر از صفر باشد.");

        RuleFor(x => x.IdempotencyKey)
            .MaximumLength(64).WithMessage("کلید یکتایی نباید بیش از ۶۴ کاراکتر باشد.");

        // Batch 56 (N17): فقط نوع کلاینت پذیرفته می‌شود؛ آدرس بازگشت از تنظیمات انتخاب می‌شود.
        RuleFor(x => x.ReturnTarget)
            .Must(target => string.IsNullOrWhiteSpace(target)
                            || new[] { "web", "android", "ios" }
                                .Contains(target.Trim(), StringComparer.OrdinalIgnoreCase))
            .WithMessage("نوع کلاینت بازگشت باید web، android یا ios باشد.");
    }
}
