using Asp.Versioning;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.User;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.RateLimiting;
using Online_Store_Application.Extensions;
using System.Security.Claims;

namespace Online_Store_Application.Controllers
{
    [ApiController]
    [ApiVersion(1.0)]
    [Route("api/v{version:apiVersion}/auth")]
    // F-04: پاسخ‌های احراز هویت و «من» به کاربر جاری وابسته‌اند و هرگز کش نمی‌شوند.
    [OutputCache(NoStore = true)]
    public class AuthController : ControllerBase
    {
        private readonly IAuthService _authService;
        private readonly IOtpService _otpService;

        public AuthController(IAuthService authService, IOtpService otpService)
        {
            _authService = authService;
            _otpService = otpService;
        }

        /// <summary>
        /// Batch 46: ارسال کد تأیید ۶ رقمی با پیامک (مرحلهٔ ۱ ثبت‌نام). پاسخ برای هر شمارهٔ معتبر یکسان است، حساب داشته باشد یا نه.
        /// سقف هر شماره → 429 RATE_LIMIT_EXCEEDED با Retry-After؛ سقف هر IP → 429 RATE_LIMIT_EXCEEDED؛ بودجهٔ روزانه یا خطای
        /// ارائه‌دهنده → 503 OTP_SEND_UNAVAILABLE با Retry-After؛ شمارهٔ غیرموبایل ایران → 422 VALIDATION_ERROR.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("otp/send")]
        [EnableRateLimiting(RateLimitPolicies.OtpSend)]
        [ProducesResponseType(typeof(OtpSendResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
        public async Task<ActionResult<OtpSendResultDto>> SendOtp(
            [FromBody] OtpSendDto dto,
            CancellationToken cancellationToken)
        {
            var result = await _otpService.SendAsync(dto, HttpContext.GetClientRequestInfo().IpAddress, cancellationToken);
            return Ok(result);
        }

        /// <summary>
        /// Batch 46: تأیید کد (مرحلهٔ ۲). موفق → <c>verificationToken</c> یک‌بار مصرف برای <c>auth/register</c>.
        /// کد نادرست → 422 OTP_INVALID؛ منقضی → 422 OTP_EXPIRED؛ پس از ۵ تلاش نادرست کد مرده است → 429 OTP_TOO_MANY_ATTEMPTS.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("otp/verify")]
        [EnableRateLimiting(RateLimitPolicies.OtpVerify)]
        [ProducesResponseType(typeof(OtpVerifyResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult<OtpVerifyResultDto>> VerifyOtp(
            [FromBody] OtpVerifyDto dto,
            CancellationToken cancellationToken)
        {
            var result = await _otpService.VerifyAsync(dto, cancellationToken);
            return Ok(result);
        }

        /// <summary>Phase 17 (Batch 108): ورود مستقیم بدون رمز عبور با شماره موبایل و کد پیامکی (Purpose = Login).</summary>
        [AllowAnonymous]
        [HttpPost("otp/login")]
        [EnableRateLimiting(RateLimitPolicies.OtpVerify)]
        [ProducesResponseType(typeof(AuthResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult<AuthResultDto>> LoginWithOtp(
            [FromBody] OtpLoginDto dto,
            CancellationToken cancellationToken)
            => Ok(await _authService.LoginWithOtpAsync(dto, HttpContext.GetClientRequestInfo(), cancellationToken));

        /// <summary>
        /// ثبت‌نام کاربر جدید (مرحلهٔ ۳). Batch 46 (N9): فقط با <c>phoneVerificationToken</c> از <c>auth/otp/verify</c> برای همین شماره؛
        /// بدون آن 422 PHONE_NOT_VERIFIED. شمارهٔ تکراری (فقط پس از تأیید کد) 409 USER_PHONE_EXISTS.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("register")]
        [EnableRateLimiting(RateLimitPolicies.Register)]
        [ProducesResponseType(typeof(AuthResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult<AuthResultDto>> Register(
            [FromBody] RegisterDto dto,
            CancellationToken cancellationToken)
        {
            var result =
                await _authService.RegisterAsync(dto, HttpContext.GetClientRequestInfo(), cancellationToken);

            return Ok(result);
        }

        /// <summary>
        /// ورود کاربر و دریافت AccessToken و RefreshToken. شماره یا رمز نادرست (یا حساب بدون اجازهٔ ورود) → همان 401 عمومی.
        /// Batch 47: قفل ۱۵ دقیقه‌ای (403 ACCOUNT_LOCKED) حذف شد؛ پس از ۵ خطا از یک IP برای یک شماره، تلاش‌های بعدی همان
        /// (IP، شماره) با تأخیر رو به رشد 429 TOO_MANY_ATTEMPTS با Retry-After می‌گیرند. limiter: هر (IP، شماره) و سقف کل هر IP.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("login")]
        [EnableRateLimiting(RateLimitPolicies.Login)]
        [ProducesResponseType(typeof(AuthResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult<AuthResultDto>> Login(
            [FromBody] LoginDto dto,
            CancellationToken cancellationToken)
        {
            var tokenResult = await _authService.LoginAsync(dto, HttpContext.GetClientRequestInfo(), cancellationToken);
            if (tokenResult == null)
                return Unauthorized(new ProblemDetails
                {
                    Status = StatusCodes.Status401Unauthorized,
                    Title = "Unauthorized",
                    Detail = "شماره تماس یا رمز عبور اشتباه است",
                    Instance = HttpContext.Request.Path
                });

            return Ok(tokenResult);
        }

        /// <summary>دریافت اطلاعات پروفایل کاربر احراز هویت شده.</summary>
        [Authorize]
        [HttpGet("me")]
        [ProducesResponseType(typeof(UserProfileDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult<UserProfileDto>> Me(CancellationToken cancellationToken)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userId, out var parsedUserId))
                return Unauthorized();

            var profile = await _authService.GetProfileAsync(parsedUserId, cancellationToken);
            return profile is null ? Unauthorized() : Ok(profile);
        }

        /// <summary>تازه‌سازی توکن احراز هویت با استفاده از RefreshToken.</summary>
        [AllowAnonymous]
        [HttpPost("refresh")]
        [EnableRateLimiting(RateLimitPolicies.Refresh)]
        [ProducesResponseType(typeof(AuthResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult<AuthResultDto>> Refresh(
            [FromBody] RefreshTokenDto dto,
            CancellationToken cancellationToken)
        {
            var tokenResult = await _authService.RefreshTokenAsync(dto.RefreshToken, dto.DeviceId, cancellationToken);
            if (tokenResult == null)
                return Unauthorized(new ProblemDetails
                {
                    Status = StatusCodes.Status401Unauthorized,
                    Title = "Unauthorized",
                    Detail = "توکن منقضی یا نامعتبر است",
                    Instance = HttpContext.Request.Path
                });

            return Ok(tokenResult);
        }

        /// <summary>خروج از نشست جاری و ابطال توکن‌ها.</summary>
        [Authorize]
        [HttpPost("logout")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult> Logout(CancellationToken cancellationToken)
        {
            var sessionId = User.FindFirstValue("SessionId");

            if (!Guid.TryParse(sessionId, out var sid))
                return Unauthorized();

            await _authService.LogoutSessionAsync(sid, cancellationToken);

            return NoContent();
        }

        /// <summary>
        /// Batch 47: خروج از همهٔ نشست‌های کاربر جاری (همهٔ دستگاه‌ها)؛ همهٔ access و refresh tokenها در درخواست بعدی رد می‌شوند.
        /// </summary>
        [Authorize]
        [HttpPost("logout-all")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult> LogoutAll(CancellationToken cancellationToken)
        {
            if (!TryGetUserId(out var userId))
                return Unauthorized();

            await _authService.LogoutAllAsync(userId, cancellationToken);
            return NoContent();
        }

        /// <summary>
        /// Batch 47: نشست‌های فعال کاربر جاری (دستگاه، IP، User-Agent، زمان ورود و آخرین فعالیت)؛ نشست همین درخواست
        /// <c>isCurrent = true</c> دارد. نشست‌های کاربران دیگر هرگز دیده نمی‌شوند.
        /// </summary>
        [Authorize]
        [HttpGet("sessions")]
        [ProducesResponseType(typeof(IReadOnlyList<SessionDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult<IReadOnlyList<SessionDto>>> GetSessions(CancellationToken cancellationToken)
        {
            if (!TryGetUserId(out var userId))
                return Unauthorized();

            var current = Guid.TryParse(User.FindFirstValue("SessionId"), out var sid) ? sid : (Guid?)null;
            return Ok(await _authService.GetSessionsAsync(userId, current, cancellationToken));
        }

        /// <summary>
        /// Batch 47: بستن یکی از نشست‌های خود کاربر (مثلاً دستگاه گم‌شده). نشست کاربر دیگر یا ناموجود → 404 SESSION_NOT_FOUND؛
        /// نشستی که قبلاً بسته شده → همان 204.
        /// </summary>
        [Authorize]
        [HttpDelete("sessions/{id:guid}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        public async Task<ActionResult> RevokeSession(Guid id, CancellationToken cancellationToken)
        {
            if (!TryGetUserId(out var userId))
                return Unauthorized();

            await _authService.RevokeSessionAsync(userId, id, cancellationToken);
            return NoContent();
        }

        /// <summary>
        /// Batch 47: درخواست کد بازیابی رمز با پیامک. پاسخ برای هر شمارهٔ معتبر یکسان است (200، همان بدنهٔ <c>otp/send</c>)؛
        /// پیامک فقط به حساب فعال و غیرسیستمی می‌رود. سقف‌ها همان سقف‌های <c>otp/send</c> است (429 RATE_LIMIT_EXCEEDED،
        /// 503 OTP_SEND_UNAVAILABLE)؛ شمارهٔ غیرموبایل ایران → 422 VALIDATION_ERROR.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("password/forgot")]
        [EnableRateLimiting(RateLimitPolicies.OtpSend)]
        [ProducesResponseType(typeof(OtpSendResultDto), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
        public async Task<ActionResult<OtpSendResultDto>> ForgotPassword(
            [FromBody] ForgotPasswordDto dto,
            CancellationToken cancellationToken)
        {
            var result = await _otpService.SendAsync(
                new OtpSendDto { PhoneNumber = dto.PhoneNumber, Purpose = Application.Entities.OtpPurpose.PasswordReset },
                HttpContext.GetClientRequestInfo().IpAddress,
                cancellationToken);
            return Ok(result);
        }

        /// <summary>
        /// Batch 47: رمز تازه با کد پیامکی. موفق → 204؛ همهٔ نشست‌ها و توکن‌های قبلی باطل می‌شوند و باید دوباره وارد شد.
        /// کد نادرست، مصرف‌شده یا حساب بدون اجازهٔ ورود → 422 OTP_INVALID؛ منقضی → 422 OTP_EXPIRED؛ پس از ۵ تلاش نادرست
        /// → 429 OTP_TOO_MANY_ATTEMPTS؛ رمز ضعیف → 422 VALIDATION_ERROR.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("password/reset")]
        [EnableRateLimiting(RateLimitPolicies.OtpVerify)]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult> ResetPassword(
            [FromBody] ResetPasswordDto dto,
            CancellationToken cancellationToken)
        {
            await _authService.ResetPasswordAsync(dto, HttpContext.GetClientRequestInfo(), cancellationToken);
            return NoContent();
        }

        /// <summary>
        /// Batch 47: تغییر رمز کاربر واردشده. موفق → 204؛ همهٔ نشست‌ها (از جمله همین) باطل می‌شوند و باید با رمز تازه وارد شد.
        /// رمز فعلی نادرست → 400 CURRENT_PASSWORD_INVALID؛ تلاش‌های نادرست زیاد → 429 TOO_MANY_ATTEMPTS با Retry-After؛
        /// رمز تازهٔ ضعیف یا برابر رمز فعلی → 422 VALIDATION_ERROR.
        /// </summary>
        [Authorize]
        [HttpPost("password/change")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
        public async Task<ActionResult> ChangePassword(
            [FromBody] ChangePasswordDto dto,
            CancellationToken cancellationToken)
        {
            if (!TryGetUserId(out var userId))
                return Unauthorized();

            await _authService.ChangePasswordAsync(userId, dto, HttpContext.GetClientRequestInfo(), cancellationToken);
            return NoContent();
        }

        private bool TryGetUserId(out int userId) =>
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}