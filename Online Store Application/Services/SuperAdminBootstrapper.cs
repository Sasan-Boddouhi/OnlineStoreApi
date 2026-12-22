using Application.Common.Helpers;
using Application.Entities;
using DataLayer.Context;
using Microsoft.EntityFrameworkCore;

namespace Online_Store_Application.Services;

/// <summary>
/// بوت‌استرپ یک‌بارهٔ SuperAdmin (Phase 1).
///
/// قواعد امنیتی:
/// - هیچ هاردکد اعتبارنامه‌ای وجود ندارد (به‌تبعیت از SEC-02).
/// - منبع هویت فقط env var «BOOTSTRAP_SUPERADMIN_PHONE» است و فقط کاربری با شمارهٔ تأییدشده (Batch 46) نقش می‌گیرد.
/// - اگر کاربر پیدا نشد یا متغیر تنظیم نشده بود: فقط LogWarning و عدم crash.
/// - idempotent: اگر هر کاربری از قبل SuperAdmin باشد، هیچ کاری نمی‌کند.
/// - BackgroundService است تا راه‌اندازی برنامه به در دسترس بودن دیتابیس گره نخورد.
/// </summary>
public sealed class SuperAdminBootstrapper : BackgroundService
{
    private const string SuperAdminRoleCode = "SuperAdmin";
    private const string BootstrapPhoneKey = "BOOTSTRAP_SUPERADMIN_PHONE";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SuperAdminBootstrapper> _logger;

    public SuperAdminBootstrapper(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<SuperAdminBootstrapper> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var superAdminRole = await db.Role
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Code == SuperAdminRoleCode, stoppingToken);

            if (superAdminRole is null)
            {
                _logger.LogWarning(
                    "SuperAdmin bootstrap skipped: role '{RoleCode}' not found. Apply the RBAC migration first.",
                    SuperAdminRoleCode);
                return;
            }

            var alreadyBootstrapped = await db.UserRole
                .AsNoTracking()
                .AnyAsync(ur => ur.RoleId == superAdminRole.RoleId, stoppingToken);

            if (alreadyBootstrapped)
                return;

            var configuredPhone = _configuration[BootstrapPhoneKey];

            if (string.IsNullOrWhiteSpace(configuredPhone))
            {
                _logger.LogWarning(
                    "SuperAdmin bootstrap skipped: '{Key}' is not set. No SuperAdmin exists yet.",
                    BootstrapPhoneKey);
                return;
            }

            // directive 2 (Batch 48b): شماره‌ها فقط به شکل استاندارد ذخیره شده‌اند.
            var phone = IranianPhoneNumber.NormalizeOrNull(configuredPhone);
            if (phone is null)
            {
                _logger.LogWarning("SuperAdmin bootstrap skipped: '{Key}' is not a valid Iranian mobile number.", BootstrapPhoneKey);
                return;
            }

            // Batch 44: حساب سیستمی (IsSystem، مثلاً مالک نشانی انبار پلتفرم) هرگز نقش نمی‌گیرد.
            // Batch 46 (review §9.3 قاعدهٔ ۵): فقط شماره‌ای که مالکش با OTP تأیید کرده (یا پیش از Batch 46 وجود داشت).
            var user = await db.User
                .FirstOrDefaultAsync(u => u.PhoneNumber == phone && !u.IsSystem && u.PhoneNumberConfirmed, stoppingToken);

            if (user is null)
            {
                _logger.LogWarning(
                    "SuperAdmin bootstrap skipped: no user with a confirmed phone number matches the configured phone number. " +
                    "Register that phone with the OTP flow first.");
                return;
            }

            db.UserRole.Add(new UserRole
            {
                UserId = user.UserId,
                RoleId = superAdminRole.RoleId
            });

            await db.SaveChangesAsync(stoppingToken);

            _logger.LogInformation(
                "SuperAdmin bootstrap completed for user {UserId}.", user.UserId);
        }
        catch (OperationCanceledException)
        {
            // خاموش شدن برنامه — طبیعی است.
        }
        catch (Exception ex)
        {
            // استارپ نباید هرگز به این مرحله وابسته باشد.
            _logger.LogWarning(ex, "SuperAdmin bootstrap skipped due to an unexpected error.");
        }
    }
}