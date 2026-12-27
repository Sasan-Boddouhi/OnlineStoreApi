using BusinessLogic.DTOs.Qa;
using FluentValidation;

namespace BusinessLogic.Validators.Qa;

public sealed class CreateProductQuestionDtoValidator : AbstractValidator<CreateProductQuestionDto>
{
    public CreateProductQuestionDtoValidator()
    {
        RuleFor(x => x.Body)
            .NotEmpty().WithMessage("متن پرسش الزامی است.")
            .MinimumLength(5).WithMessage("متن پرسش باید دست‌کم ۵ کاراکتر باشد.")
            .MaximumLength(1000).WithMessage("متن پرسش نباید بیش از ۱۰۰۰ کاراکتر باشد.");
    }
}

public sealed class CreateProductAnswerDtoValidator : AbstractValidator<CreateProductAnswerDto>
{
    public CreateProductAnswerDtoValidator()
    {
        RuleFor(x => x.Body)
            .NotEmpty().WithMessage("متن پاسخ الزامی است.")
            .MinimumLength(2).WithMessage("متن پاسخ باید دست‌کم ۲ کاراکتر باشد.")
            .MaximumLength(2000).WithMessage("متن پاسخ نباید بیش از ۲۰۰۰ کاراکتر باشد.");
    }
}