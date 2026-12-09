using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BusinessLogic.DTOs.Coupon;

namespace BusinessLogic.Services.Interfaces;

public interface ICouponService
{
    Task<BusinessLogic.DTOs.Shared.PagedResult<CouponDto>> GetAllAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<CouponDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
    Task<CouponDto?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<CouponDto> CreateAsync(CreateCouponDto dto, CancellationToken cancellationToken = default);
    Task<CouponDto?> UpdateAsync(int id, UpdateCouponDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>Batch 66 — مصرف یک کوپن: سفارش‌هایی که آن را استفاده کرده‌اند (جدیدترین اول).</summary>
    Task<BusinessLogic.DTOs.Shared.PagedResult<CouponUsageDto>> GetUsageAsync(
        int couponId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);
}
