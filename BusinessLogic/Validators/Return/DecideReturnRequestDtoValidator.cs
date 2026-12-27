using BusinessLogic.DTOs.Return;
using FluentValidation;

namespace BusinessLogic.Validators.Return;

/// <summary>Batch 64 — اعتبارسنجی تصمیم مرجوعی.</summary>
public class DecideReturnRequestDtoValidator : AbstractValidator<DecideReturnRequestDto>
{
    public DecideReturnRequestDtoValidator()
    {
        RuleFor(x => x.Note)
            .MaximumLength(1000).WithMessage("توضیح تصمیم نباید بیش از ۱۰۰۰ کاراکتر باشد.");

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.ReturnRequestItemId)
                .GreaterThan(0).WithMessage("شناسهٔ قلم درخواست معتبر نیست.");
        });
    }
}