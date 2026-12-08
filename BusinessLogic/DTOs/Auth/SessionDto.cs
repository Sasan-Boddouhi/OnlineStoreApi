namespace BusinessLogic.DTOs.Auth;

/// <summary>Batch 47: یک نشست فعال کاربر جاری (<c>GET auth/sessions</c>).</summary>
public class SessionDto
{
    public Guid Id { get; set; }

    public string? DeviceName { get; set; }

    /// <summary>IP حل‌شدهٔ درخواست ورود (ForwardedHeaders).</summary>
    public string? IpAddress { get; set; }

    public string? UserAgent { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>آخرین ورود یا refresh موفق.</summary>
    public DateTime LastActivityUtc { get; set; }

    /// <summary>نشستی که همین درخواست با آن آمده است.</summary>
    public bool IsCurrent { get; set; }
}
