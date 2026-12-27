namespace Application.Exceptions;

/// <summary>Batch 56 (SEC-17): نسخهٔ کلاینت پایین‌تر از کمینهٔ تنظیم‌شده است (HTTP 426).</summary>
public class UpgradeRequiredException : AppException
{
    public UpgradeRequiredException(ErrorCodeInfo info, string? message = null)
        : base(info, message)
    {
    }
}