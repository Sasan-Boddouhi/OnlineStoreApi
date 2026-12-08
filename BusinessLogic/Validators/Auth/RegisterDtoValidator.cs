using FluentValidation;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.Validators.Common;
using BusinessLogic.Common.Validation;

namespace BusinessLogic.Validators.Auth
{
    public class RegisterDtoValidator : AbstractValidator<RegisterDto>
    {
        public RegisterDtoValidator()
        {
            RuleFor(x => x.FirstName)
                .NotEmpty().WithMessage("نام الزامی است")
                .MaximumLength(100).WithMessage("نام نمی‌تواند بیش از 100 کاراکتر باشد");

            RuleFor(x => x.LastName)
                .NotEmpty().WithMessage("نام خانوادگی الزامی است")
                .MaximumLength(100).WithMessage("نام خانوادگی نمی‌تواند بیش از 100 کاراکتر باشد");

            RuleFor(x => x.PhoneNumber)
                .NotEmpty().WithMessage("شماره تماس الزامی است")
                .MustBeIranianMobile();

            // Batch 47 (SEC-03): سیاست مشترک رمز (≥ ۸، حداقل یک حرف و یک رقم).
            RuleFor(x => x.Password)
                .MustBeStrongPassword();

            RuleFor(x => x.Email)
                .EmailAddress().When(x => !string.IsNullOrEmpty(x.Email))
                .WithMessage("ایمیل معتبر نیست");

            // Batch 11 (F-41): فقط قالب کافی نیست؛ 1400/13/40 از regex می‌گذشت و در تبدیل به میلادی 500 می‌داد.
            RuleFor(x => x.DateOfBirth)
                .Must(PersianDateValidator.IsValid).When(x => !string.IsNullOrEmpty(x.DateOfBirth))
                .WithMessage("فرمت تاریخ تولد باید YYYY/MM/DD باشد و تاریخ معتبری باشد");
        }
    }
}