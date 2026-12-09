using BusinessLogic.DTOs.Return;
using FluentValidation;

namespace BusinessLogic.Validators.Return;

/// <summary>Batch 64 — تأیید برگشت وجه مرجوعی فقط با شمارهٔ پیگیری بانکی.</summary>
public class ConfirmReturnRefundDtoValidator : AbstractValidator<ConfirmReturnRefundDto>
{
    public ConfirmReturnRefundDtoValidator()
    {
        RuleFor(x => x.BankReference)
            .NotEmpty().WithMessage("شمارهٔ پیگیری بانکی برگشت وجه الزامی است.")
            .MaximumLength(100).WithMessage("شمارهٔ پیگیری نباید بیش از ۱۰۰ کاراکتر باشد.");

        RuleFor(x => x.Note)
            .MaximumLength(1000).WithMessage("توضیحات نباید بیش از ۱۰۰۰ کاراکتر باشد.");
    }
}