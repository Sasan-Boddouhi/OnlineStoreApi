using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.User;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces
{
    public interface IAuthService
    {
        // F-20: client همان IP و User-Agent خوانده‌شده از خود درخواست HTTP است، نه از بدنه.
        Task<AuthResultDto> RegisterAsync(RegisterDto dto, ClientRequestInfo client, CancellationToken cancellationToken = default);
        Task<AuthResultDto?> LoginAsync(LoginDto dto, ClientRequestInfo client, CancellationToken cancellationToken = default);

        /// <summary>Phase 17 (Batch 108): ورود مستقیم بدون رمز عبور با کد پیامکی (Purpose = Login).</summary>
        Task<AuthResultDto> LoginWithOtpAsync(OtpLoginDto dto, ClientRequestInfo client, CancellationToken cancellationToken = default);
        Task<AuthResultDto?> RefreshTokenAsync(string refreshToken, string? deviceId = null, CancellationToken cancellationToken = default);

        /// <summary>Batch 57: پروفایل «من» همراه نقش‌ها و مجوزهای مؤثر (از دیتابیس، نه claimهای قدیمی).</summary>
        Task<BusinessLogic.DTOs.User.UserProfileDto?> GetProfileAsync(int userId, CancellationToken cancellationToken = default);
        Task LogoutSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);
        Task LogoutAllAsync(int userId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Batch 47: رمز تازه با کد بازیابی (<see cref="Application.Entities.OtpPurpose.PasswordReset"/>). کد نادرست، مصرف‌شده یا
        /// حساب سیستمی/غیرفعال → 422 OTP_INVALID. موفق: SecurityStamp عوض و همهٔ نشست‌ها باطل می‌شوند.
        /// </summary>
        Task ResetPasswordAsync(ResetPasswordDto dto, ClientRequestInfo client, CancellationToken cancellationToken = default);

        /// <summary>
        /// Batch 47: تغییر رمز با رمز فعلی. رمز فعلی نادرست → 400 CURRENT_PASSWORD_INVALID (و در کندسازی ورود شمرده می‌شود).
        /// موفق: SecurityStamp عوض و همهٔ نشست‌ها (از جمله نشست جاری) باطل می‌شوند.
        /// </summary>
        Task ChangePasswordAsync(int userId, ChangePasswordDto dto, ClientRequestInfo client, CancellationToken cancellationToken = default);

        /// <summary>Batch 47: نشست‌های فعال (نه منقضی) همین کاربر؛ تازه‌ترین فعالیت اول.</summary>
        Task<IReadOnlyList<SessionDto>> GetSessionsAsync(int userId, Guid? currentSessionId, CancellationToken cancellationToken = default);

        /// <summary>Batch 47: یکی از نشست‌های خود کاربر را می‌بندد؛ نشست کاربر دیگر یا ناموجود → 404 SESSION_NOT_FOUND.</summary>
        Task RevokeSessionAsync(int userId, Guid sessionId, CancellationToken cancellationToken = default);
    }
}