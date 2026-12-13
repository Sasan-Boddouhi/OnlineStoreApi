namespace BusinessLogic.DTOs.User;

/// <summary>
/// Batch 57 (F-21): نمای «من» برای کلاینت؛ نقش‌ها و مجوزهای مؤثر را هم می‌دهد تا فرانت مناطق مدیریتی را
/// بر اساس مجوز نشان/پنهان کند (نه بر اساس نام نقش).
/// </summary>
public sealed class UserProfileDto
{
    public int UserId { get; set; }
    public string FullName { get; set; } = null!;
    public string PhoneNumber { get; set; } = null!;
    public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> Permissions { get; set; } = Array.Empty<string>();
}