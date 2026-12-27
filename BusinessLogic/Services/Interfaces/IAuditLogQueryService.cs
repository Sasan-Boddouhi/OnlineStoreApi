using BusinessLogic.DTOs.Audit;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces
{
    /// <summary>
    /// Batch 66 — خواندن رکوردهای حسابرسی برای ادمین با صفحه‌بندی و فیلتر
    /// (کاربر، کنش، موجودیت، شناسهٔ موجودیت و بازهٔ تاریخ). جدیدترین رکورد اول.
    /// </summary>
    public interface IAuditLogQueryService
    {
        Task<PagedResult<AuditLogDto>> GetAsync(
            int? userId,
            string? action,
            string? entityName,
            string? entityId,
            DateTime? fromUtc,
            DateTime? toUtc,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default);
    }
}