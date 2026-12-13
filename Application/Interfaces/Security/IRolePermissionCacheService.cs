namespace Application.Interfaces.Security;

/// <summary>
/// Batch 87 (FP 27) — کش مجوزها به‌ازای هر نقش با ابطال فوری هنگام ایجاد/ویرایش/حذف نقش.
/// </summary>
public interface IRolePermissionCacheService
{
    Task<bool> HasPermissionAsync(IReadOnlyCollection<string> roleCodes, string permission, CancellationToken ct = default);

    Task InvalidateRoleAsync(string roleCode, CancellationToken ct = default);
}
