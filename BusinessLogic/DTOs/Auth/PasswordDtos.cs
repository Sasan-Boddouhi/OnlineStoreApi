namespace BusinessLogic.DTOs.Auth;

/// <summary>
/// Batch 47: درخواست کد بازیابی رمز. پاسخ برای هر شمارهٔ معتبر یکسان است (همان <see cref="OtpSendResultDto"/>)؛
/// پیامک فقط به حساب فعال و غیرسیستمی می‌رود. شماره با نرمال‌ساز مشترک (Batch 48b) پذیرفته می‌شود.
/// </summary>
public class ForgotPasswordDto
{
    public string PhoneNumber { get; set; } = null!;
}

/// <summary>Batch 47: رمز تازه با کد پیامکی <c>auth/password/forgot</c>. موفق → 204 و همهٔ نشست‌ها بسته می‌شوند.</summary>
public class ResetPasswordDto
{
    public string PhoneNumber { get; set; } = null!;

    /// <summary>کد ۶ رقمی (ارقام فارسی و عربی هم پذیرفته می‌شوند).</summary>
    public string Code { get; set; } = null!;

    /// <summary>دست‌کم ۸ نویسه با حداقل یک حرف و یک رقم.</summary>
    public string NewPassword { get; set; } = null!;
}

/// <summary>Batch 47: تغییر رمز کاربر واردشده. موفق → 204 و همهٔ نشست‌ها (از جمله همین) بسته می‌شوند.</summary>
public class ChangePasswordDto
{
    public string CurrentPassword { get; set; } = null!;

    /// <summary>دست‌کم ۸ نویسه با حداقل یک حرف و یک رقم؛ نباید همان رمز فعلی باشد.</summary>
    public string NewPassword { get; set; } = null!;
}
