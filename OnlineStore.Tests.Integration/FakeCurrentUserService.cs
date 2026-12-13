using System.Security.Claims;
using Application.Common.Constants;
using Application.Exceptions;
using Application.Interfaces;
using DataLayer.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace OnlineStore.Tests.Integration;

/// <summary>
/// کاربر جاری قابل تنظیم، تا تست‌های مالکیت بتوانند خود را جای کاربر واقعی بگذارند.
/// Batch 57: بررسی مجوز هم مثل پیاده‌سازی واقعی از RolePermission می‌آید؛ برای تست‌های سرویسی که
/// HTTP ندارند، نقش تنظیم‌شده به مجوزهای همان نقش در Seed نگاشت می‌شود.
/// Batch 89 (FP 34): به‌صورت پیش‌فرض ناشناس (anonymous) پاسخ می‌دهد تا هیچ تستی ناخواسته با هویت Admin اجرا نشود.
/// </summary>
public sealed class FakeCurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly AppDbContext? _dbContext;

    private int? _currentUserId;
    private string? _currentUserRole;

    public FakeCurrentUserService(IHttpContextAccessor? httpContextAccessor = null, AppDbContext? dbContext = null)
    {
        _httpContextAccessor = httpContextAccessor;
        _dbContext = dbContext;
    }

    /// <summary>مجوزهای صریح اضافه برای تست‌های نقش سفارشی بدون HTTP.</summary>
    public HashSet<string> GrantedPermissions { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int CurrentUserId
    {
        get => _currentUserId ?? 0;
        set
        {
            _currentUserId = value;
            Authenticated = true;
            if (CurrentUserName == "Anonymous")
                CurrentUserName = $"TestUser-{value}";
        }
    }

    public string CurrentUserName { get; set; } = "Anonymous";

    public string? CurrentUserRole
    {
        get => _currentUserRole;
        set
        {
            _currentUserRole = value;
            if (!string.IsNullOrWhiteSpace(value))
                Authenticated = true;
        }
    }

    public bool Authenticated { get; set; }

    public int GetCurrentUserId()
        => TryGetCurrentUserId() ?? throw new UnauthorizedException("کاربر احراز هویت نشده است.", "UNAUTHENTICATED");

    public int? TryGetCurrentUserId()
    {
        var httpUser = _httpContextAccessor?.HttpContext?.User;
        if (httpUser?.Identity?.IsAuthenticated == true)
        {
            var idClaim = httpUser.FindFirst(ClaimTypes.NameIdentifier)?.Value
                       ?? httpUser.FindFirst("sub")?.Value;
            if (int.TryParse(idClaim, out var id))
                return id;
        }

        return Authenticated ? _currentUserId : null;
    }

    public string GetCurrentUserName()
    {
        var httpUser = _httpContextAccessor?.HttpContext?.User;
        if (httpUser?.Identity?.IsAuthenticated == true && !string.IsNullOrEmpty(httpUser.Identity.Name))
            return httpUser.Identity.Name;

        return Authenticated && !string.IsNullOrWhiteSpace(CurrentUserName) ? CurrentUserName : "Anonymous";
    }

    public string? GetCurrentUserRole()
    {
        var httpUser = _httpContextAccessor?.HttpContext?.User;
        if (httpUser?.Identity?.IsAuthenticated == true)
        {
            var roleClaim = httpUser.FindFirst(ClaimTypes.Role)?.Value
                         ?? httpUser.FindFirst("role")?.Value;
            if (!string.IsNullOrEmpty(roleClaim))
                return roleClaim;
        }

        return Authenticated ? _currentUserRole : null;
    }

    public bool IsAuthenticated()
    {
        var httpUser = _httpContextAccessor?.HttpContext?.User;
        if (httpUser?.Identity != null)
            return httpUser.Identity.IsAuthenticated;

        return Authenticated;
    }

    public async Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(permission))
            return false;

        var httpUser = _httpContextAccessor?.HttpContext?.User;
        if (httpUser?.Identity?.IsAuthenticated == true)
        {
            var roleCodes = httpUser.FindAll(ClaimTypes.Role)
                .Select(c => c.Value)
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (roleCodes.Length == 0)
                return false;

            if (_dbContext is not null)
            {
                return await _dbContext.RolePermission
                    .AsNoTracking()
                    .AnyAsync(rp => roleCodes.Contains(rp.Role.Code)
                                    && rp.Role.IsActive
                                    && (rp.Permission.Code == permission
                                        || rp.Permission.Code == PermissionCodes.AdminFull),
                        cancellationToken);
            }

            return roleCodes.Any(role => Allows(role, permission));
        }

        if (!Authenticated)
            return false;

        return GrantedPermissions.Contains(PermissionCodes.AdminFull)
               || GrantedPermissions.Contains(permission)
               || Allows(_currentUserRole, permission);
    }

    public bool HasPermission(string permission)
    {
        if (string.IsNullOrWhiteSpace(permission))
            return false;

        var httpUser = _httpContextAccessor?.HttpContext?.User;
        if (httpUser?.Identity?.IsAuthenticated == true)
        {
            if (httpUser.FindAll("Permission")
                .Any(c => string.Equals(c.Value, permission, StringComparison.OrdinalIgnoreCase)
                          || string.Equals(c.Value, PermissionCodes.AdminFull, StringComparison.OrdinalIgnoreCase)))
                return true;

            return httpUser.FindAll(ClaimTypes.Role)
                .Select(c => c.Value)
                .Any(role => Allows(role, permission));
        }

        if (!Authenticated)
            return false;

        return GrantedPermissions.Contains(PermissionCodes.AdminFull)
               || GrantedPermissions.Contains(permission)
               || Allows(_currentUserRole, permission);
    }

    /// <summary>admin.full یعنی کل دسترسی‌ها؛ نقش‌های دیگر فقط مجوز دقیق خودشان.</summary>
    private static bool Allows(string? role, string permission)
    {
        var permissions = PermissionsForRole(role);
        return permissions.Contains(permission) || permissions.Contains(PermissionCodes.AdminFull);
    }

    /// <summary>همان ماتریس Seed تست (TestDataSeed) برای سرویس‌هایی که HTTP ندارند.</summary>
    private static string[] PermissionsForRole(string? role)
    {
        if (string.Equals(role, RoleConstants.SuperAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return new[]
            {
                PermissionCodes.AdminFull, PermissionCodes.CatalogProductsWrite, PermissionCodes.UsersManage,
                PermissionCodes.EmployeesManage, PermissionCodes.OrdersRead, PermissionCodes.SellerManage,
                PermissionCodes.FinanceRead
            };
        }

        if (string.Equals(role, RoleConstants.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return new[]
            {
                PermissionCodes.AdminFull, PermissionCodes.CatalogProductsWrite, PermissionCodes.UsersManage,
                PermissionCodes.EmployeesManage, PermissionCodes.OrdersRead, PermissionCodes.FinanceRead
            };
        }

        if (string.Equals(role, RoleConstants.Manager, StringComparison.OrdinalIgnoreCase))
            return new[] { PermissionCodes.CatalogProductsWrite, PermissionCodes.OrdersRead };

        if (string.Equals(role, RoleConstants.Seller, StringComparison.OrdinalIgnoreCase))
            return new[] { PermissionCodes.OrdersRead };

        return Array.Empty<string>();
    }
}
