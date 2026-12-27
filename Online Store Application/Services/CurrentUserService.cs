using Application.Exceptions;
using Application.Interfaces;
using Application.Interfaces.Security;
using DataLayer.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace Online_Store_Application.Services
{
    public class CurrentUserService : ICurrentUserService
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IServiceProvider? _serviceProvider;

        // جلوگیری از چرخهٔ DI میان AppDbContext → AuditInterceptor → CurrentUserService → AppDbContext / RolePermissionCacheService؛
        // وابستگی‌های دیتابیس/کش فقط در زمان فراخوانی HasPermissionAsync از همین scope حل می‌شوند.
        public CurrentUserService(
            IHttpContextAccessor httpContextAccessor,
            IServiceProvider? serviceProvider = null)
        {
            _httpContextAccessor = httpContextAccessor;
            _serviceProvider = serviceProvider;
        }

        public string GetCurrentUserName()
        {
            var name = _httpContextAccessor.HttpContext?.User?.Identity?.Name;
            return !string.IsNullOrEmpty(name) ? name : "Anonymous";
        }

        public int? TryGetCurrentUserId()
        {
            var user = _httpContextAccessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
                return null;

            var userIdClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (int.TryParse(userIdClaim, out var userId))
                return userId;

            return null;
        }


        public int GetCurrentUserId()
        {
            var user = _httpContextAccessor.HttpContext?.User;
            if (user == null || user.Identity == null || !user.Identity.IsAuthenticated)
                throw new UnauthorizedException("کاربر احراز هویت نشده است.", "UNAUTHENTICATED");

            var userIdClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
                throw new UnauthorizedException("شناسه کاربر در توکن معتبر نیست.", "INVALID_USER_CLAIM");

            return userId;
        }

        public string? GetCurrentUserRole()

        {
            var user = _httpContextAccessor.HttpContext?.User;
            return user?.FindFirst(ClaimTypes.Role)?.Value;
        }

        /// <summary>
        /// Batch 57 (F-21): تنها منبع حقیقت دسترسی، جدول RolePermission است. یک نقش با نام «Admin» بدون
        /// مجوز admin.full هیچ دسترسی مدیریتی ندارد و یک نقش سفارشی با همان مجوز دارد.
        /// </summary>
        public async Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(permission))
                return false;

            var user = _httpContextAccessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
                return false;

            var roleCodes = user.FindAll(ClaimTypes.Role)
                .Select(c => c.Value)
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (roleCodes.Length == 0)
                return false;

            var rolePermissionCache = _serviceProvider?.GetService<IRolePermissionCacheService>();

            if (rolePermissionCache is not null)
                return await rolePermissionCache.HasPermissionAsync(roleCodes, permission, cancellationToken);

            var dbContext = _serviceProvider?.GetService<AppDbContext>();

            if (dbContext is null)
                return false;

            return await dbContext.RolePermission
                .AsNoTracking()
                .AnyAsync(rp => roleCodes.Contains(rp.Role.Code)
                                && rp.Role.IsActive
                                && (rp.Permission.Code == permission
                                    || rp.Permission.Code == Application.Common.Constants.PermissionCodes.AdminFull),
                    cancellationToken);
        }

        /// <summary>Batch 57: مجوزهای داخل توکن (claim «Permission»)؛ بدون رفت‌وبرگشت به دیتابیس.</summary>
        public bool HasPermission(string permission)
        {
            if (string.IsNullOrWhiteSpace(permission))
                return false;

            var user = _httpContextAccessor.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true)
                return false;

            return user.FindAll("Permission")
                .Any(c => string.Equals(c.Value, permission, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(c.Value, Application.Common.Constants.PermissionCodes.AdminFull, StringComparison.OrdinalIgnoreCase));
        }


    }
}