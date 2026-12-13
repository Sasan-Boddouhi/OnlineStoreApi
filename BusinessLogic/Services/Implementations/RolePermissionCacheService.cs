using Application.Common.Constants;
using Application.Entities;
using Application.Interfaces;
using Application.Interfaces.Security;
using Microsoft.EntityFrameworkCore;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 87 (FP 27) — کش مجوزها به‌ازای هر نقش با ابطال فوری هنگام تغییر نقش در <see cref="RoleService"/>.
/// همان قاعدهٔ Batch 57 حفظ می‌شود: نقش باید فعال باشد و یا مجوز دقیق یا <see cref="PermissionCodes.AdminFull"/> داشته باشد.
/// </summary>
public sealed class RolePermissionCacheService : IRolePermissionCacheService
{
    public static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    private readonly IUnitOfWork _unitOfWork;
    private readonly ICacheService? _cacheService;
    private readonly TimeProvider _timeProvider;

    public RolePermissionCacheService(
        IUnitOfWork unitOfWork,
        ICacheService? cacheService = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<bool> HasPermissionAsync(
        IReadOnlyCollection<string> roleCodes,
        string permission,
        CancellationToken ct = default)
    {
        if (roleCodes is null || roleCodes.Count == 0 || string.IsNullOrWhiteSpace(permission))
            return false;

        var distinctCodes = roleCodes
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctCodes.Count == 0)
            return false;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var missingCodes = new List<string>();

        foreach (var code in distinctCodes)
        {
            if (_cacheService is not null)
            {
                var cached = await _cacheService.GetAsync<CachedRolePermissions>(RoleCacheKey(code), ct);
                if (cached is not null && cached.ExpiresAtUtc > now)
                {
                    if (cached.IsActive && Grants(cached.Permissions, permission))
                        return true;
                    continue;
                }
            }

            missingCodes.Add(code);
        }

        if (missingCodes.Count == 0)
            return false;

        var missingLower = missingCodes.Select(c => c.ToLowerInvariant()).ToList();

        var roles = await _unitOfWork.Repository<Role>()
            .Query()
            .AsNoTracking()
            .Where(r => missingLower.Contains(r.Code.ToLower()))
            .Select(r => new
            {
                r.Code,
                r.IsActive,
                Permissions = r.RolePermissions.Select(rp => rp.Permission.Code).ToList()
            })
            .ToListAsync(ct);

        var granted = false;
        foreach (var role in roles)
        {
            if (_cacheService is not null)
            {
                var entry = new CachedRolePermissions(role.IsActive, role.Permissions, now.Add(CacheTtl));
                await _cacheService.SetAsync(RoleCacheKey(role.Code), entry, CacheTtl, ct);
            }

            if (role.IsActive && Grants(role.Permissions, permission))
                granted = true;
        }

        return granted;
    }

    public async Task InvalidateRoleAsync(string roleCode, CancellationToken ct = default)
    {
        if (_cacheService is null || string.IsNullOrWhiteSpace(roleCode))
            return;

        await _cacheService.RemoveAsync(RoleCacheKey(roleCode), ct);
    }

    private static bool Grants(IReadOnlyList<string> permissions, string requiredPermission)
    {
        for (var i = 0; i < permissions.Count; i++)
        {
            var code = permissions[i];
            if (string.Equals(code, requiredPermission, StringComparison.OrdinalIgnoreCase)
                || string.Equals(code, PermissionCodes.AdminFull, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string RoleCacheKey(string roleCode) => $"auth:role-perms:{roleCode.Trim().ToLowerInvariant()}";

    public sealed record CachedRolePermissions(bool IsActive, List<string> Permissions, DateTime ExpiresAtUtc);
}
