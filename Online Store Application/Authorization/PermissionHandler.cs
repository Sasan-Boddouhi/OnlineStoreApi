using System.Security.Claims;
using Application.Interfaces.Security;
using Microsoft.AspNetCore.Authorization;

namespace Online_Store_Application.Authorization;

/// <summary>
/// بررسی می‌کند آیا یکی از نقش‌های کاربر (claim های Role در JWT) مجوز درخواستی یا admin.full را دارد یا نه.
/// Batch 87 (FP 27): خواندن مجوزها به‌ازای هر نقش از <see cref="IRolePermissionCacheService"/> کش می‌شود
/// و با ویرایش نقش در <c>RoleService</c> فوراً باطل می‌گردد.
/// </summary>
public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    private readonly IRolePermissionCacheService _rolePermissionCache;

    public PermissionHandler(IRolePermissionCacheService rolePermissionCache)
    {
        _rolePermissionCache = rolePermissionCache;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
            return;

        var roleCodes = context.User
            .FindAll(ClaimTypes.Role)
            .Select(c => c.Value)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (roleCodes.Length == 0)
            return;

        if (await _rolePermissionCache.HasPermissionAsync(roleCodes, requirement.Permission))
            context.Succeed(requirement);
    }
}
