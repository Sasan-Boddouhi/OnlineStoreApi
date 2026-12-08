using BusinessLogic.DTOs.Auth;
using BusinessLogic.Validators.Common;
using FluentValidation;

namespace BusinessLogic.Validators.Auth;

/// <summary>Batch 47: شماره با نرمال‌ساز مشترک (Batch 48b) سنجیده می‌شود.</summary>
public class ForgotPasswordDtoValidator : AbstractValidator<ForgotPasswordDto>
{
    public ForgotPasswordDtoValidator()
    {
        RuleFor(x => x.PhoneNumber)
            .NotEmpty().WithMessage("شماره تماس الزامی است")
            .MustBeIranianMobile();
    }
}

/// <summary>Batch 47: شماره (نرمال‌ساز مشترک)، کد ۶ رقمی و رمز تازه با سیاست مشترک.</summary>
public class ResetPasswordDtoValidator : AbstractValidator<ResetPasswordDto>
{
    public ResetPasswordDtoValidator()
    {
        RuleFor(x => x.PhoneNumber)
            .NotEmpty().WithMessage("شماره تماس الزامی است")
            .MustBeIranianMobile();

        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("کد تأیید الزامی است")
            .Must(code => OtpCodeText.TryNormalize(code, out _)).WithMessage("کد تأیید باید ۶ رقم باشد");

        RuleFor(x => x.NewPassword)
            .MustBeStrongPassword();
    }
}

/// <summary>Batch 47: رمز فعلی الزامی؛ رمز تازه با سیاست مشترک و متفاوت از رمز فعلی.</summary>
public class ChangePasswordDtoValidator : AbstractValidator<ChangePasswordDto>
{
    public ChangePasswordDtoValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty().WithMessage("رمز عبور فعلی الزامی است")
            .MaximumLength(PasswordPolicy.MaxLength).WithMessage($"رمز عبور نمی‌تواند بیش از {PasswordPolicy.MaxLength} کاراکتر باشد");

        RuleFor(x => x.NewPassword)
            .MustBeStrongPassword()
            .NotEqual(x => x.CurrentPassword).WithMessage("رمز عبور تازه باید با رمز فعلی فرق داشته باشد");
    }
}
