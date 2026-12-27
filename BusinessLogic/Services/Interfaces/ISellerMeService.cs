using Application.Entities;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces
{
    /// <summary>
    /// Batch 65 — نمای «خودِ فروشنده»: سفارش‌ها، بدهی‌ها و صورت‌حساب. فروشنده از هویت درخواست
    /// تعیین می‌شود، نه از پارامتر مسیر (بدون IDOR).
    /// </summary>
    public interface ISellerMeService
    {
        /// <summary>سفارش‌های فروشندهٔ جاری؛ فیلتر وضعیت، بازهٔ تاریخ و شمارهٔ سفارش.</summary>
        Task<PagedResult<SellerOrderDto>> GetOrdersAsync(
            OrderStatus? status,
            DateTime? fromUtc,
            DateTime? toUtc,
            string? orderNumber,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default);

        /// <summary>بدهی‌های فروشندهٔ جاری؛ فیلتر تسویه‌شده/باز.</summary>
        Task<PagedResult<SellerDebtDto>> GetDebtsAsync(
            bool? settled,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default);

        /// <summary>صورت‌حساب فروشندهٔ جاری در یک بازه؛ بدون بازه، همهٔ تاریخ.</summary>
        Task<SellerStatementDto> GetStatementAsync(
            DateTime? fromUtc,
            DateTime? toUtc,
            CancellationToken cancellationToken = default);
    }
}