using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Diagnostics;
using Application.Entities;
using Application.Exceptions;
using Application.Helper;
using Application.Interfaces;
using Application.Interfaces.Security;
using Application.Options;
using AutoMapper;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.User;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace BusinessLogic.Services.Implementations;

public sealed class AuthService : IAuthService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IMapper _mapper;
    private readonly ILogger<AuthService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly UserSessionOptions _sessionOptions;
    private readonly IOtpService _otpService;
    private readonly ILoginThrottle _loginThrottle;
    private readonly ITokenValidationService? _tokenValidationService;

    private static readonly ActivitySource ActivitySource = new("OnlineStore.Auth");

    /// <summary>
    /// Batch 47: برای شمارهٔ بدون حساب هم یک مقایسهٔ BCrypt انجام می‌شود تا زمان پاسخ وجود حساب را لو ندهد.
    /// یک بار با همان hasher ساخته می‌شود (هزینهٔ یکسان با رمزهای واقعی).
    /// </summary>
    private static string? _timingEqualizerHash;

    private const int DefaultMaxSessions = 5;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public AuthService(
        IUnitOfWork unitOfWork,
        IJwtTokenService jwtTokenService,
        IPasswordHasher passwordHasher,
        IMapper mapper,
        ILogger<AuthService> logger,
        TimeProvider timeProvider,
        IOptions<UserSessionOptions> sessionOptions,
        IOtpService otpService,
        ILoginThrottle loginThrottle,
        ITokenValidationService? tokenValidationService = null)
    {
        _unitOfWork = unitOfWork;
        _jwtTokenService = jwtTokenService;
        _passwordHasher = passwordHasher;
        _mapper = mapper;
        _logger = logger;
        _timeProvider = timeProvider;
        _sessionOptions = sessionOptions.Value;
        _otpService = otpService;
        _loginThrottle = loginThrottle;
        _tokenValidationService = tokenValidationService;
    }

    // ================= REGISTER =================
    public async Task<AuthResultDto> RegisterAsync(RegisterDto dto, ClientRequestInfo client, CancellationToken ct = default)
    {
        using var activity = ActivitySource.StartActivity("RegisterUser", ActivityKind.Internal);

        // Batch 48b: فقط شکل استاندارد 09… جست‌وجو و ذخیره می‌شود؛ +98… و ارقام فارسی همان شماره‌اند.
        var phone = IranianPhoneNumber.NormalizeOrThrow(dto.PhoneNumber);

        await _unitOfWork.BeginTransactionAsync(ct);

        try
        {
            // Batch 46 (N9): ثبت‌نام فقط با کد تأییدشدهٔ همین شماره کامل می‌شود. این بررسی پیش از جست‌وجوی حساب است، پس
            // بدون دریافت پیامک نمی‌توان فهمید شماره‌ای حساب دارد (ضد شمارش). توکن یک‌بار مصرف است و اگر ثبت‌نام
            // به هر دلیل شکست بخورد، با rollback تراکنش دوباره قابل استفاده می‌شود.
            await _otpService.ConsumeVerificationAsync(phone, OtpPurpose.Register, dto.PhoneVerificationToken, ct);

            var exists = await _unitOfWork.Repository<User>()
                .AnyAsync(x => x.PhoneNumber == phone, ct);

            if (exists)
            {
                activity?.SetStatus(ActivityStatusCode.Error, "Phone already exists");
                // Batch 11b: موبایل تکراری مانند ایمیل تکراری تعارض است (409)، نه ورودی نامعتبر.
                throw new ConflictException("شماره تماس تکراری است.", "USER_PHONE_EXISTS");
            }

            // Batch 11 (F-41): ایمیل در دیتابیس یکتاست؛ تکرار آن پیش‌تر به خطای ذخیره‌سازی می‌رسید.
            var email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim();
            if (email is not null
                && await _unitOfWork.Repository<User>().AnyAsync(x => x.Email == email, ct))
            {
                activity?.SetStatus(ActivityStatusCode.Error, "Email already exists");
                throw new ConflictException("این ایمیل قبلاً ثبت شده است.", "USER_EMAIL_EXISTS");
            }

            var user = new User
            {
                FirstName = dto.FirstName,
                LastName = dto.LastName,
                PhoneNumber = phone,
                PhoneNumberConfirmed = true,
                Email = email,
                DateOfBirth = !string.IsNullOrWhiteSpace(dto.DateOfBirth)
                    ? PersianDateHelper.ToGregorian(dto.DateOfBirth)
                    : null,
                PasswordHash = _passwordHasher.Hash(dto.Password),
                IsActive = true,
                SecurityStamp = Guid.NewGuid().ToString()
            };

            await _unitOfWork.Repository<User>().AddAsync(user, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // M7.11: Auto-provision Customer profile for newly registered users
            var customerRepo = _unitOfWork.Repository<Customer>();
            if (customerRepo != null)
            {
                var customer = new Customer { UserId = user.UserId };
                await customerRepo.AddAsync(customer, ct);
                await _unitOfWork.SaveChangesAsync(ct);
            }

            // NOTE: do NOT call LimitActiveSessionsAsync here (no active sessions yet)

            var session = CreateSession(user.UserId, new SessionMetadataDto(dto.DeviceId, dto.DeviceName, client.IpAddress, client.UserAgent, client.Platform, client.AppVersion));

            _logger.LogInformation("User {UserId} registered and creating initial session", user.UserId);

            await _unitOfWork.Repository<UserSession>().AddAsync(session, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            // Create tokens inside same transaction so registration is atomic
            var authResult = await CreateAuthResultAsync(user, session, ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            OnlineStoreMetrics.UserRegistrations.Add(1);

            activity?.SetTag("user.id", user.UserId);
            activity?.SetTag("session.id", session.Id);
            activity?.SetStatus(ActivityStatusCode.Ok);

            return authResult;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    // ================= LOGIN =================
    public async Task<AuthResultDto?> LoginAsync(LoginDto dto, ClientRequestInfo client, CancellationToken ct = default)
    {
        using var activity = ActivitySource.StartActivity("Login", ActivityKind.Internal);

        OnlineStoreMetrics.LoginAttempts.Add(1);

        // Batch 48b: جست‌وجو فقط با شکل استاندارد 09…؛ شمارهٔ غیرقابل نرمال‌سازی مانند کاربر ناموجود است (همان 401).
        var phone = IranianPhoneNumber.NormalizeOrNull(dto.PhoneNumber);

        // Batch 47 (SEC-03): به‌جای قفل ۱۵ دقیقه‌ای حساب، هر (شماره، IP) پس از چند خطا با تأخیر رو به رشد کند می‌شود.
        // بررسی پیش از جست‌وجوی حساب است و برای شمارهٔ بدون حساب هم دقیقاً همین‌طور (بدون نشانهٔ وجود حساب).
        var throttleKey = ThrottleKey(phone, dto.PhoneNumber);
        EnsureNotThrottled(throttleKey, client.IpAddress, activity);

        var user = phone is null
            ? null
            : await _unitOfWork.Repository<User>()
                .FirstOrDefaultAsync(
                    new Spec<User>()
                        .Where(u => u.PhoneNumber == phone)
                        // Batch 44: حساب سیستمی (IsSystem) مثل حساب غیرفعال هرگز وارد نمی‌شود (همان 401، بدون نشانهٔ وجود حساب).
                        .Where(u => u.IsActive && !u.IsSystem)
                        .AsTracking(),
                    ct);

        if (user is null)
        {
            // همان هزینهٔ BCrypt حساب واقعی، تا زمان پاسخ هم وجود حساب را لو ندهد.
            _passwordHasher.Verify(dto.Password ?? string.Empty, TimingEqualizerHash());
            _loginThrottle.RecordFailure(throttleKey, client.IpAddress);

            OnlineStoreMetrics.LoginFailure.Add(
                1,
                new KeyValuePair<string, object?>("reason", "user_not_found"));

            _logger.LogWarning("Login failed. User not found");
            activity?.SetStatus(ActivityStatusCode.Error, "User not found");
            return null;
        }

        activity?.SetTag("user.id", user.UserId);

        if (!_passwordHasher.Verify(dto.Password, user.PasswordHash))
        {
            // Batch 47: FailedLoginAttempts فقط شمارش اطلاعاتی خطاهای پشت‌سرهم است و دیگر حساب را قفل نمی‌کند.
            user.FailedLoginAttempts++;
            await _unitOfWork.SaveChangesAsync(ct);
            _loginThrottle.RecordFailure(throttleKey, client.IpAddress);

            OnlineStoreMetrics.LoginFailure.Add(
                1,
                new KeyValuePair<string, object?>("reason", "invalid_password"));

            _logger.LogWarning("Invalid password for {UserId}", user.UserId);
            activity?.SetTag("auth.failed_attempts", user.FailedLoginAttempts);
            activity?.SetStatus(ActivityStatusCode.Error, "Invalid password");

            return null;
        }

        _loginThrottle.RecordSuccess(throttleKey, client.IpAddress);

        // LockoutEnd (قفل قدیمی پیش از Batch 47) دیگر خوانده نمی‌شود؛ با ورود موفق پاک می‌شود.
        user.FailedLoginAttempts = 0;
        user.LockoutEnd = null;

        await _unitOfWork.SaveChangesAsync(ct);

        // Begin transaction to make session + token creation atomic
        await _unitOfWork.BeginTransactionAsync(ct);

        try
        {
            // enforce max active sessions per user (revokes oldest sessions and their tokens)
            await LimitActiveSessionsAsync(user.UserId, DefaultMaxSessions, ct);

            var session = CreateSession(user.UserId, new SessionMetadataDto(dto.DeviceId, dto.DeviceName, client.IpAddress, client.UserAgent, client.Platform, client.AppVersion));

            _logger.LogInformation("User {UserId} logged in", user.UserId);

            await _unitOfWork.Repository<UserSession>().AddAsync(session, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            var result = await CreateAuthResultAsync(user, session, ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            activity?.SetTag("session.id", session.Id);
            activity?.SetStatus(ActivityStatusCode.Ok);

            OnlineStoreMetrics.LoginSuccess.Add(1);

            return result;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    // ================= OTP LOGIN (Batch 108) =================
    public async Task<AuthResultDto> LoginWithOtpAsync(OtpLoginDto dto, ClientRequestInfo client, CancellationToken ct = default)
    {
        using var activity = ActivitySource.StartActivity("LoginWithOtp", ActivityKind.Internal);
        OnlineStoreMetrics.LoginAttempts.Add(1);

        var phone = IranianPhoneNumber.NormalizeOrThrow(dto.PhoneNumber);
        var throttleKey = ThrottleKey(phone, dto.PhoneNumber);
        EnsureNotThrottled(throttleKey, client.IpAddress, activity);

        // Verify outside transaction so wrong attempts persist in AttemptCount.
        var verified = await _otpService.VerifyAsync(
            new OtpVerifyDto { PhoneNumber = phone, Code = dto.Code, Purpose = OtpPurpose.Login }, ct);

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await _otpService.ConsumeVerificationAsync(phone, OtpPurpose.Login, verified.VerificationToken, ct);

            var user = await _unitOfWork.Repository<User>()
                .FirstOrDefaultAsync(
                    new Spec<User>()
                        .Where(u => u.PhoneNumber == phone)
                        .Where(u => u.IsActive && !u.IsSystem)
                        .AsTracking(),
                    ct)
                ?? throw new UnprocessableEntityException(ErrorCodes.OtpInvalid.Message, ErrorCodes.OtpInvalid.Code);

            user.PhoneNumberConfirmed = true;
            user.FailedLoginAttempts = 0;
            user.LockoutEnd = null;
            await _unitOfWork.SaveChangesAsync(ct);

            await LimitActiveSessionsAsync(user.UserId, DefaultMaxSessions, ct);
            var session = CreateSession(
                user.UserId,
                new SessionMetadataDto(dto.DeviceId, dto.DeviceName, client.IpAddress, client.UserAgent, client.Platform, client.AppVersion));

            await _unitOfWork.Repository<UserSession>().AddAsync(session, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            var result = await CreateAuthResultAsync(user, session, ct);
            await _unitOfWork.CommitTransactionAsync(ct);

            _loginThrottle.RecordSuccess(throttleKey, client.IpAddress);
            OnlineStoreMetrics.LoginSuccess.Add(1);
            activity?.SetTag("user.id", user.UserId);
            activity?.SetTag("session.id", session.Id);
            activity?.SetStatus(ActivityStatusCode.Ok);
            return result;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    // ================= REFRESH =================
    public async Task<AuthResultDto?> RefreshTokenAsync(string refreshToken, string? deviceId = null, CancellationToken ct = default)
    {
        using var activity = ActivitySource.StartActivity("RefreshToken", ActivityKind.Internal);

        var identifier = ComputeSha256Hash(refreshToken);

        var token = await _unitOfWork.Repository<RefreshTokenEntity>()
            .FirstOrDefaultAsync(
                new Spec<RefreshTokenEntity>()
                    .Where(t => t.TokenIdentifier == identifier)
                    .Include(t => t.Session)
                    .Include(t => t.User)
                    .AsTracking(),
                ct);

        if (token is null)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Token not found");
            return null;
        }

        // M7.11: Validate user active status. Deactivated/suspended users must not refresh tokens.
        if (token.User is null || !token.User.CanSignIn)
        {
            if (token.Session != null)
            {
                await RevokeSessionAndTokensAsync(token.Session, "User account is inactive", ct, useTransaction: false);
            }
            activity?.SetStatus(ActivityStatusCode.Error, "User inactive");
            throw new UnauthorizedException("حساب کاربری غیرفعال است.", "USER_INACTIVE");
        }

        // Batch 56 (SEC-18) / Phase 17 (Batch 112): تازه‌سازی به دستگاه همان نشست گره می‌خورد (fail-closed).
        // حذف یا ناهماهنگی deviceId در نشستی که DeviceId دارد، نشست را باطل می‌کند.
        if (token.Session is not null
            && !string.IsNullOrWhiteSpace(token.Session.DeviceId)
            && (string.IsNullOrWhiteSpace(deviceId)
                || !string.Equals(deviceId.Trim(), token.Session.DeviceId, StringComparison.Ordinal)))
        {
            await RevokeSessionAndTokensAsync(token.Session, "Refresh token presented from a different or missing device", ct, useTransaction: false);
            activity?.SetStatus(ActivityStatusCode.Error, "Device mismatch");
            throw new UnauthorizedException(ErrorCodes.SessionDeviceMismatch.Message, ErrorCodes.SessionDeviceMismatch.Code);
        }

        activity?.SetTag("user.id", token.UserId);
        activity?.SetTag("session.id", token.SessionId);

        // Batch 11 (F-19): تشخیص استفادهٔ دوباره پیش از بررسی انقضا می‌آید تا توکن دزدیده‌شده
        // حتی اگر منقضی هم شده باشد نشست را باطل کند.
        if (token.IsRevoked)
        {
            if (token.Session is null || token.Session.Status != UserSession.SessionStatus.Active)
            {
                // نشست قبلاً بسته شده (خروج، انقضا، باطل‌سازی)؛ چیزی برای محافظت نمانده است.
                activity?.SetStatus(ActivityStatusCode.Error, "Session inactive");
                return null;
            }

            var rotatedAt = token.RevokedAtUtc ?? DateTime.MinValue;
            var insideGraceWindow = token.ReplacedByTokenId != null
                && UtcNow - rotatedAt <= _sessionOptions.RefreshReuseGracePeriod;

            if (insideGraceWindow)
            {
                // دو درخواست هم‌زمان (مثلاً دو تب) با یک توکن: درخواست دوم فقط رد می‌شود و نشست می‌ماند.
                _logger.LogInformation("Rotated refresh token presented inside the grace window (UserId={UserId}, SessionId={SessionId})", token.UserId, token.SessionId);
                activity?.SetStatus(ActivityStatusCode.Error, "Stale refresh token (grace window)");
                return null;
            }

            // توکن چرخیده پس از بازهٔ تحمل، یا توکن باطل‌شده: نشانهٔ سرقت. کل خانواده (نشست و همهٔ توکن‌هایش) باطل می‌شود.
            OnlineStoreMetrics.RefreshTokenReuse.Add(1);
            _logger.LogWarning("Refresh token reuse detected for UserId={UserId}, SessionId={SessionId}", token.UserId, token.SessionId);
            // call without starting a nested transaction (caller may already be in a transaction)
            await RevokeSessionAndTokensAsync(token.Session, "Refresh token reuse detected", ct, useTransaction: false);

            activity?.SetStatus(ActivityStatusCode.Error, "Refresh token reuse detected");
            return null;
        }

        // If expired by expiry date -> revoke and return null
        if (token.ExpiryDate < UtcNow)
        {
            token.IsRevoked = true;
            token.RevokedAtUtc = UtcNow;

            // عمر refresh token همان بازهٔ بی‌کاری (با سقف مطلق) است و هر نشست فقط یک توکن زنده دارد؛
            // پس انقضای توکن یعنی نشست هم دیگر قابل تمدید نیست.
            if (token.Session is { Status: UserSession.SessionStatus.Active })
                token.Session.Status = UserSession.SessionStatus.Expired;

            await _unitOfWork.SaveChangesAsync(ct);
            if (_tokenValidationService is not null)
                await _tokenValidationService.InvalidateSessionAsync(token.SessionId, ct);
            _logger.LogInformation("Expired refresh token used (UserId={UserId}, SessionId={SessionId})", token.UserId, token.SessionId);
            activity?.SetStatus(ActivityStatusCode.Error, "Refresh token expired");
            return null;
        }

        // SEC-14 (Batch 71): ردیف با همان شناسهٔ SHA-256 پیدا شده است؛ TokenHash و BCrypt حذف شدند و
        // مقایسهٔ ثابت‌زمانِ همان هش جایش را می‌گیرد (بدون یک هش و verify اضافه در هر refresh).
        if (!MatchesTokenIdentifier(refreshToken, token.TokenIdentifier))
        {
            // signature mismatch -> treat as suspicious and revoke session
            _logger.LogWarning("Refresh token signature mismatch for UserId={UserId}, SessionId={SessionId}", token.UserId, token.SessionId);
            activity?.SetStatus(ActivityStatusCode.Error, "Refresh token signature mismatch");
            if (token.Session != null)
            {
                await RevokeSessionAndTokensAsync(token.Session, "Refresh token signature mismatch", ct, useTransaction: false);
            }
            return null;
        }

        if (token.Session is null || token.Session.Status != UserSession.SessionStatus.Active)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Session inactive");
            return null;
        }

        // Batch 11 (F-13): بی‌کاری از آخرین ورود یا refresh موفق سنجیده می‌شود، نه از آخرین درخواست.
        if (token.Session.IsIdleExpired(_sessionOptions.IdleTimeout, UtcNow) || token.Session.IsAbsoluteExpired(UtcNow))
        {
            token.Session.Status = UserSession.SessionStatus.Expired;
            await _unitOfWork.SaveChangesAsync(ct);
            if (_tokenValidationService is not null)
                await _tokenValidationService.InvalidateSessionAsync(token.Session.Id, ct);
            activity?.SetStatus(ActivityStatusCode.Error, "Session expired");
            return null;
        }

        await _unitOfWork.BeginTransactionAsync(ct);

        try
        {
            // Create new refresh token entity (rotation) and link old -> new atomically
            var newRefreshPlain = _jwtTokenService.GenerateRefreshToken();

            var newEntity = new RefreshTokenEntity
            {
                UserId = token.UserId,
                SessionId = token.SessionId,
                TokenIdentifier = ComputeSha256Hash(newRefreshPlain),
                CreatedAt = UtcNow,
                ExpiryDate = RefreshTokenExpiry(token.Session),
                IsRevoked = false
            };

            await _unitOfWork.Repository<RefreshTokenEntity>().AddAsync(newEntity, ct);
            await _unitOfWork.SaveChangesAsync(ct); // obtain newEntity.Id

            // Mark old token as rotated (revoked) and point to the replacement
            token.IsRevoked = true;
            token.RevokedAtUtc = UtcNow;
            token.ReplacedByTokenId = newEntity.Id;

            token.Session.LastActivityUtc = UtcNow;

            await _unitOfWork.SaveChangesAsync(ct);

            var accessToken = await GenerateAccessTokenAsync(token.User, token.Session.Id, ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            activity?.SetStatus(ActivityStatusCode.Ok);

            return new AuthResultDto
            {
                AccessToken = accessToken,
                RefreshToken = newRefreshPlain,
                User = _mapper.Map<UserDto>(token.User)
            };
        }
        catch (DbUpdateConcurrencyException ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);

            _logger.LogWarning(
                ex,
                "Refresh token concurrency conflict for UserId {UserId}, TokenId {TokenId}",
                token?.UserId,
                token?.Id);

            activity?.SetStatus(ActivityStatusCode.Error, "Refresh token concurrency conflict");
            return null;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    // ================= LOGOUT =================
    public async Task LogoutSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        using var activity = ActivitySource.StartActivity("LogoutSession", ActivityKind.Internal);
        activity?.SetTag("session.id", sessionId);

        var session = await _unitOfWork.Repository<UserSession>()
            .GetByIdAsync(sessionId, ct);

        if (session is null)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Session not found");
            return;
        }

        if (session.Status != UserSession.SessionStatus.Active)
        {
            activity?.SetStatus(ActivityStatusCode.Ok, "Already revoked");
            return;
        }

        activity?.SetTag("user.id", session.UserId);

        await RevokeSessionAndTokensAsync(session, "User logout", ct);
        activity?.SetStatus(ActivityStatusCode.Ok);
    }

    public async Task LogoutAllAsync(int userId, CancellationToken ct = default)
    {
        await _unitOfWork.BeginTransactionAsync(ct);

        try
        {
            var sessions = await _unitOfWork.Repository<UserSession>()
                .ListAsync(
                    new Spec<UserSession>()
                        .Where(x => x.UserId == userId && x.Status == UserSession.SessionStatus.Active)
                        .AsTracking(),
                    ct);

            foreach (var session in sessions)
            {
                await RevokeSessionAndTokensAsync(
                    session,
                    "Logout all",
                    ct,
                    useTransaction: false);
            }

            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    // ================= PASSWORD (Batch 47) =================
    public async Task ResetPasswordAsync(ResetPasswordDto dto, ClientRequestInfo client, CancellationToken ct = default)
    {
        using var activity = ActivitySource.StartActivity("ResetPassword", ActivityKind.Internal);

        // directive 2 (Batch 48b): همان نرمال‌ساز مشترک.
        var phone = IranianPhoneNumber.NormalizeOrThrow(dto.PhoneNumber);

        // تأیید کد بیرون از تراکنش ذخیره می‌شود: کد نادرست حتماً در سقف تلاش‌ها شمرده می‌شود (rollback آن را پاک نمی‌کند).
        // حساب سیستمی همین‌جا OTP_INVALID می‌گیرد (OtpService.VerifyAsync).
        var verified = await _otpService.VerifyAsync(
            new OtpVerifyDto { PhoneNumber = phone, Code = dto.Code, Purpose = OtpPurpose.PasswordReset }, ct);

        await _unitOfWork.BeginTransactionAsync(ct);

        try
        {
            await _otpService.ConsumeVerificationAsync(phone, OtpPurpose.PasswordReset, verified.VerificationToken, ct);

            // پاسخ مالک به Batch 49b: حساب سیستمی یا غیرفعال هرگز رمز تازه نمی‌گیرد؛ پاسخ همان «کد نادرست» است.
            var user = await _unitOfWork.Repository<User>()
                .FirstOrDefaultAsync(
                    new Spec<User>()
                        .Where(u => u.PhoneNumber == phone)
                        .Where(u => u.IsActive && !u.IsSystem)
                        .AsTracking(),
                    ct)
                ?? throw new UnprocessableEntityException(ErrorCodes.OtpInvalid.Message, ErrorCodes.OtpInvalid.Code);

            user.PasswordHash = _passwordHasher.Hash(dto.NewPassword);
            // کد پیامکی همین شماره ثابت کرد که شماره مال اوست.
            user.PhoneNumberConfirmed = true;
            await RotateCredentialsAndEndSessionsAsync(user, "Password reset", ct);

            await _unitOfWork.CommitTransactionAsync(ct);

            _loginThrottle.RecordSuccess(phone, client.IpAddress);
            _logger.LogInformation("Password reset for {UserId}; every session was revoked", user.UserId);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    public async Task ChangePasswordAsync(int userId, ChangePasswordDto dto, ClientRequestInfo client, CancellationToken ct = default)
    {
        using var activity = ActivitySource.StartActivity("ChangePassword", ActivityKind.Internal);
        activity?.SetTag("user.id", userId);

        var user = await _unitOfWork.Repository<User>()
            .FirstOrDefaultAsync(
                new Spec<User>()
                    .Where(u => u.UserId == userId)
                    .Where(u => u.IsActive && !u.IsSystem)
                    .AsTracking(),
                ct)
            ?? throw new UnauthorizedException(ErrorCodes.Unauthenticated.Message, ErrorCodes.Unauthenticated.Code);

        // حدس رمز فعلی با یک توکن دزدیده‌شده همان کندسازی ورود را دارد.
        EnsureNotThrottled(user.PhoneNumber, client.IpAddress, activity);

        if (!_passwordHasher.Verify(dto.CurrentPassword, user.PasswordHash))
        {
            _loginThrottle.RecordFailure(user.PhoneNumber, client.IpAddress);
            _logger.LogWarning("Password change with a wrong current password for {UserId}", userId);
            activity?.SetStatus(ActivityStatusCode.Error, "Wrong current password");
            throw new BusinessException(ErrorCodes.CurrentPasswordInvalid.Message, ErrorCodes.CurrentPasswordInvalid.Code);
        }

        await _unitOfWork.BeginTransactionAsync(ct);

        try
        {
            user.PasswordHash = _passwordHasher.Hash(dto.NewPassword);
            await RotateCredentialsAndEndSessionsAsync(user, "Password changed", ct);

            await _unitOfWork.CommitTransactionAsync(ct);
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }

        _loginThrottle.RecordSuccess(user.PhoneNumber, client.IpAddress);
        _logger.LogInformation("Password changed for {UserId}; every session was revoked", userId);
        activity?.SetStatus(ActivityStatusCode.Ok);
    }

    // ================= SESSIONS (Batch 47) =================
    public async Task<IReadOnlyList<SessionDto>> GetSessionsAsync(int userId, Guid? currentSessionId, CancellationToken ct = default)
    {
        var now = UtcNow;

        var sessions = await _unitOfWork.Repository<UserSession>()
            .ListAsync(
                new Spec<UserSession>()
                    .Where(s => s.UserId == userId
                                && s.Status == UserSession.SessionStatus.Active
                                && s.AbsoluteExpiryUtc > now)
                    .OrderByDescending(s => s.LastActivityUtc),
                ct);

        return sessions
            .Where(s => !s.IsIdleExpired(_sessionOptions.IdleTimeout, now))
            .Select(s => new SessionDto
            {
                Id = s.Id,
                DeviceName = s.DeviceName,
                IpAddress = s.IpAddress,
                UserAgent = s.UserAgent,
                CreatedAtUtc = s.CreatedAtUtc,
                LastActivityUtc = s.LastActivityUtc,
                IsCurrent = currentSessionId == s.Id
            })
            .ToList();
    }

    public async Task RevokeSessionAsync(int userId, Guid sessionId, CancellationToken ct = default)
    {
        // نشست کاربر دیگر مثل نشست ناموجود است (404)، تا شناسهٔ نشست دیگران قابل آزمودن نباشد.
        var session = await _unitOfWork.Repository<UserSession>()
            .FirstOrDefaultAsync(
                new Spec<UserSession>()
                    .Where(s => s.Id == sessionId && s.UserId == userId)
                    .AsTracking(),
                ct)
            ?? throw new NotFoundException(ErrorCodes.SessionNotFound.Message, ErrorCodes.SessionNotFound.Code);

        // نشستی که قبلاً بسته شده دوباره بسته نمی‌شود (پاسخ همان 204).
        await RevokeSessionAndTokensAsync(session, "Revoked by the user", ct);
    }

    /// <summary>
    /// Batch 47: پس از بازیابی یا تغییر رمز — SecurityStamp تازه (همهٔ access tokenها در درخواست بعدی رد می‌شوند)، شمارش خطا
    /// پاک، و همهٔ نشست‌ها و refresh tokenهای کاربر باطل. فراخواننده تراکنش را باز و commit می‌کند.
    /// </summary>
    private async Task RotateCredentialsAndEndSessionsAsync(User user, string reason, CancellationToken ct)
    {
        user.SecurityStamp = Guid.NewGuid().ToString();
        user.FailedLoginAttempts = 0;
        user.LockoutEnd = null;

        var sessions = await _unitOfWork.Repository<UserSession>()
            .ListAsync(
                new Spec<UserSession>()
                    .Where(s => s.UserId == user.UserId && s.Status == UserSession.SessionStatus.Active)
                    .AsTracking(),
                ct);

        foreach (var session in sessions)
            await RevokeSessionAndTokensAsync(session, reason, ct, useTransaction: false);

        await _unitOfWork.SaveChangesAsync(ct);

        if (_tokenValidationService is not null)
            await _tokenValidationService.InvalidateUserSessionsAsync(user.UserId, ct);
    }

    /// <summary>Batch 47: کلید کندسازی همان شکل استاندارد شماره است؛ ورودی غیرقابل نرمال‌سازی خودش (کوتاه‌شده) کلید است.</summary>
    private static string ThrottleKey(string? canonicalPhone, string? rawInput)
    {
        if (canonicalPhone is not null)
            return canonicalPhone;

        var raw = (rawInput ?? string.Empty).Trim();
        return raw.Length > 32 ? raw[..32] : raw;
    }

    private void EnsureNotThrottled(string throttleKey, string? clientIp, Activity? activity)
    {
        var wait = _loginThrottle.GetRetryAfter(throttleKey, clientIp);
        if (wait is null)
            return;

        OnlineStoreMetrics.LoginFailure.Add(1, new KeyValuePair<string, object?>("reason", "throttled"));
        activity?.SetStatus(ActivityStatusCode.Error, "Throttled");
        throw new TooManyRequestsException(ErrorCodes.TooManyAttempts, (int)Math.Ceiling(wait.Value.TotalSeconds));
    }

    private string TimingEqualizerHash() =>
        _timingEqualizerHash ??= _passwordHasher.Hash(Guid.NewGuid().ToString("N"));

    // ================= CORE =================
    private async Task<AuthResultDto> CreateAuthResultAsync(User user, UserSession session, CancellationToken ct)
    {
        var accessToken = await GenerateAccessTokenAsync(user, session.Id, ct);

        var refreshToken = await CreateRefreshTokenAsync(session, ct);

        return new AuthResultDto
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            User = _mapper.Map<UserDto>(user)
        };
    }

    private UserSession CreateSession(int userId, SessionMetadataDto dto)
    {
        return new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DeviceId = string.IsNullOrWhiteSpace(dto.DeviceId) ? Guid.NewGuid().ToString() : dto.DeviceId,
            DeviceName = dto.DeviceName,
            IpAddress = dto.IpAddress,
            UserAgent = ComposeUserAgent(dto.UserAgent, dto.Platform, dto.AppVersion),
            CreatedAtUtc = UtcNow,
            LastActivityUtc = UtcNow,
            AbsoluteExpiryUtc = UtcNow.Add(_sessionOptions.AbsoluteLifetime),
            Status = UserSession.SessionStatus.Active
        };
    }

    /// <summary>
    /// Batch 56: پلتفرم/نسخهٔ اپ در همان ستون UserAgent ثبت می‌شوند (بدون ستون تازه) تا نشست‌ها قابل ردیابی باشند.
    /// وقتی هدرها نیامده باشند، مقدار قبلی دست‌نخورده می‌ماند.
    /// </summary>
    private static string? ComposeUserAgent(string? userAgent, string? platform, string? appVersion)
    {
        if (string.IsNullOrWhiteSpace(platform) && string.IsNullOrWhiteSpace(appVersion))
            return userAgent;

        var tag = $"[platform={platform?.Trim()}; app={appVersion?.Trim()}]";
        return string.IsNullOrWhiteSpace(userAgent) ? tag : $"{userAgent} {tag}";
    }

    private const string DefaultCustomerRole = "Customer";

    /// <summary>
    /// Phase 1 / Batch 73: نقش‌ها از جدول UserRole -> Role می‌آیند (ماژول Employee حذف شده است).
    /// یک claim به‌ازای هر نقش صادر می‌شود و موتور JWT تکرار claimهای Role را می‌پذیرد.
    /// </summary>
    private async Task<string> GenerateAccessTokenAsync(User user, Guid sessionId, CancellationToken ct)
    {
        var roles = await GetRoleCodesAsync(user.UserId, ct);
        var permissions = await GetPermissionCodesAsync(roles, ct);

        // Batch 56 (SEC-13): payload توکن حداقلی است — فقط شناسهٔ کاربر، نشست، نقش‌ها و SecurityStamp.
        // نام و شمارهٔ موبایل عمداً در توکن نیستند؛ کلاینت آن‌ها را از auth/me می‌خواند.
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new("SessionId", sessionId.ToString()),
            new("SecurityStamp", user.SecurityStamp)
        };

        foreach (var role in roles)
            claims.Add(new Claim(ClaimTypes.Role, role));

        // Batch 57: مجوزهای مؤثر برای بررسی‌های سریع در سرویس‌ها؛ تصمیم‌های endpoint از دیتابیس می‌آید.
        foreach (var permission in permissions)
            claims.Add(new Claim("Permission", permission));

        return _jwtTokenService.GenerateToken(claims);
    }

    /// <summary>Batch 57: نقش‌ها و مجوزهای مؤثر کاربر برای <c>auth/me</c>.</summary>
    public async Task<BusinessLogic.DTOs.User.UserProfileDto?> GetProfileAsync(int userId, CancellationToken cancellationToken = default)
    {
        var user = await _unitOfWork.Repository<User>().GetByIdAsync(userId, cancellationToken);
        if (user is null || !user.CanSignIn)
            return null;

        var roles = await GetRoleCodesAsync(userId, cancellationToken);
        var permissions = await GetPermissionCodesAsync(roles, cancellationToken);

        return new BusinessLogic.DTOs.User.UserProfileDto
        {
            UserId = user.UserId,
            FullName = user.FullName,
            PhoneNumber = user.PhoneNumber,
            Roles = roles,
            Permissions = permissions
        };
    }

    private async Task<IReadOnlyList<string>> GetRoleCodesAsync(int userId, CancellationToken ct)
    {
        var userRoles = await _unitOfWork.Repository<UserRole>()
            .ListAsync(
                new Spec<UserRole>()
                    .Where(ur => ur.UserId == userId)
                    .Include(ur => ur.Role),
                ct);

        var codes = userRoles
            .Where(ur => ur.Role != null && ur.Role.IsActive)
            .Select(ur => ur.Role!.Code)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (codes.Count == 0)
            return new[] { DefaultCustomerRole };

        // Batch 57: ترتیب نقش‌ها دیگر معنایی ندارد؛ «hack» رتبه‌بندی نقش (Admin اول) حذف شد.
        return codes
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Batch 57: مجوزهای مؤثر نقش‌های فعال کاربر (کدهای Permission).</summary>
    private async Task<IReadOnlyList<string>> GetPermissionCodesAsync(IReadOnlyList<string> roles, CancellationToken ct)
    {
        if (roles.Count == 0)
            return Array.Empty<string>();

        // تست‌های واحد AuthService فقط مخزن‌های موردنیاز را mock می‌کنند؛ نبودِ مخزن یعنی بدون مجوز.
        var repository = _unitOfWork.Repository<RolePermission>();
        if (repository is null)
            return Array.Empty<string>();

        var rolePermissions = await repository
            .ListAsync(
                new Spec<RolePermission>()
                    .Where(rp => roles.Contains(rp.Role.Code))
                    .Include(rp => rp.Role)
                    .Include(rp => rp.Permission),
                ct);

        return rolePermissions
            .Where(rp => rp.Role.IsActive && rp.Permission != null && !string.IsNullOrWhiteSpace(rp.Permission.Code))
            .Select(rp => rp.Permission.Code)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<string> CreateRefreshTokenAsync(UserSession session, CancellationToken ct)
    {
        var token = _jwtTokenService.GenerateRefreshToken();

        var entity = new RefreshTokenEntity
        {
            UserId = session.UserId,
            SessionId = session.Id,
            TokenIdentifier = ComputeSha256Hash(token),
            ExpiryDate = RefreshTokenExpiry(session),
            CreatedAt = UtcNow,
            IsRevoked = false
        };

        await _unitOfWork.Repository<RefreshTokenEntity>().AddAsync(entity, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return token;
    }

    /// <summary>
    /// Batch 11 (F-13): عمر refresh token برابر بازهٔ بی‌کاری است و از سقف مطلق نشست جلوتر نمی‌رود؛
    /// پس پس از بی‌کاری یا پایان عمر نشست، توکن هم دیگر پذیرفته نمی‌شود.
    /// </summary>
    private DateTime RefreshTokenExpiry(UserSession session)
    {
        var idleExpiry = UtcNow.Add(_sessionOptions.IdleTimeout);
        return idleExpiry < session.AbsoluteExpiryUtc ? idleExpiry : session.AbsoluteExpiryUtc;
    }

    private static string ComputeSha256Hash(string raw)
    {
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(raw)));
    }

    /// <summary>
    /// SEC-14 (Batch 71): مقایسهٔ ثابت‌زمان مقدار ارائه‌شده با شناسهٔ ذخیره‌شده (Base64 از SHA-256).
    /// شناسهٔ خراب یا نامعتبر عدم تطابق حساب می‌شود، نه استثنا.
    /// </summary>
    private static bool MatchesTokenIdentifier(string rawToken, string storedIdentifier)
    {
        byte[] computed;
        using (var sha = SHA256.Create())
            computed = sha.ComputeHash(Encoding.UTF8.GetBytes(rawToken));

        byte[] stored;
        try
        {
            stored = Convert.FromBase64String(storedIdentifier);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(computed, stored);
    }

    private async Task RevokeSessionAndTokensAsync(UserSession session, string reason, CancellationToken ct = default, bool useTransaction = true)
    {
        if (session is null) return;

        if (session.Status != UserSession.SessionStatus.Active)
            return;

        if (useTransaction)
            await _unitOfWork.BeginTransactionAsync(ct);

        try
        {
            // revoke session
            session.Status = UserSession.SessionStatus.Revoked;
            session.RevokedAtUtc = UtcNow;

            // revoke all refresh tokens for this session
            var tokens = await _unitOfWork.Repository<RefreshTokenEntity>()
                .ListAsync(
                    new Spec<RefreshTokenEntity>()
                        .Where(t => t.SessionId == session.Id)
                        .AsTracking(),
                    ct);

            foreach (var t in tokens)
            {
                if (!t.IsRevoked)
                {
                    t.IsRevoked = true;
                    t.RevokedAtUtc = UtcNow;
                }
            }

            await _unitOfWork.SaveChangesAsync(ct);

            if (useTransaction)
                await _unitOfWork.CommitTransactionAsync(ct);

            if (_tokenValidationService is not null)
                await _tokenValidationService.InvalidateSessionAsync(session.Id, ct);

            // security log (do not log tokens)
            _logger.LogWarning("Session {SessionId} revoked due to suspicious activity: {Reason}. UserId={UserId}", session.Id, reason, session.UserId);
        }
        catch
        {
            if (useTransaction)
                await _unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    private async Task LimitActiveSessionsAsync(int userId, int maxSessions, CancellationToken ct)
    {
        var sessions = await _unitOfWork.Repository<UserSession>()
            .ListAsync(
                new Spec<UserSession>()
                    .Where(x => x.UserId == userId && x.Status == UserSession.SessionStatus.Active)
                    .OrderBy(s => s.CreatedAtUtc)
                    .AsTracking(),
                ct);

        var removeCount = sessions.Count - maxSessions + 1;

        if (removeCount <= 0)
            return;

        foreach (var s in sessions.Take(removeCount))
        {
            // revoke session and its refresh tokens (do not start a nested transaction here)
            await RevokeSessionAndTokensAsync(s, "Session limit exceeded", ct, useTransaction: false);
        }
    }
}