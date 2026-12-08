using FluentValidation;

namespace BusinessLogic.Validators.Common;

/// <summary>
/// Batch 47 (SEC-03): تنها سیاست رمز عبور API — دست‌کم <see cref="MinLength"/> نویسه، حداکثر <see cref="MaxLength"/>،
/// با حداقل یک حرف و یک رقم (حروف و ارقام فارسی هم شمرده می‌شوند). ثبت‌نام، ساخت کاربر توسط ادمین، بازیابی رمز و تغییر رمز
/// از آن استفاده می‌کنند. ورود عمداً آن را اعمال نمی‌کند تا رمزهای قدیمی کوتاه‌تر هنوز وارد شوند (و با تغییر رمز قوی شوند).
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    public static bool HasLetter(string? value) => value is not null && value.Any(char.IsLetter);

    public static bool HasDigit(string? value) => value is not null && value.Any(char.IsDigit);

    public static IRuleBuilderOptions<T, string?> MustBeStrongPassword<T>(this IRuleBuilder<T, string?> rule)
        => rule
            .NotEmpty().WithMessage("رمز عبور الزامی است")
            .MinimumLength(MinLength).WithMessage($"رمز عبور باید حداقل {MinLength} کاراکتر باشد")
            .MaximumLength(MaxLength).WithMessage($"رمز عبور نمی‌تواند بیش از {MaxLength} کاراکتر باشد")
            .Must(HasLetter).WithMessage("رمز عبور باید حداقل یک حرف داشته باشد")
            .Must(HasDigit).WithMessage("رمز عبور باید حداقل یک رقم داشته باشد");
}
