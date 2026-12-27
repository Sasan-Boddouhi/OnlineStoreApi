using Application.Entities;
using BusinessLogic.DTOs.Return;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces
{
    /// <summary>
    /// Batch 64 — درخواست مرجوعی بسته‌به‌بسته: ثبت مشتری داخل ۷ روز، تصمیم فروشنده/ادمین،
    /// بازگشت جزئی موجودی و ثبت برگشت وجه جزئی.
    /// </summary>
    public interface IReturnRequestService
    {
        /// <summary>ثبت درخواست مرجوعی توسط مشتری برای یک بستهٔ تحویل‌شده.</summary>
        Task<ReturnRequestDto> CreateAsync(
            int orderId,
            CreateReturnRequestDto dto,
            CancellationToken cancellationToken = default);

        /// <summary>درخواست‌های مرجوعی یک سفارش؛ مشتری فقط سفارش خودش را می‌بیند، ادمین همه را.</summary>
        Task<IReadOnlyList<ReturnRequestDto>> GetForOrderAsync(
            int orderId,
            CancellationToken cancellationToken = default);

        /// <summary>صف درخواست‌ها؛ فروشنده فقط بسته‌های خودش را می‌بیند، ادمین همه را.</summary>
        Task<PagedResult<ReturnRequestDto>> GetQueueAsync(
            ReturnRequestStatus? status,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default);

        /// <summary>تصمیم فروشنده/ادمین. تأیید، مرجوعی جزئی و ثبت مبلغ برگشت را انجام می‌دهد.</summary>
        Task<ReturnRequestDto> DecideAsync(
            int returnRequestId,
            DecideReturnRequestDto dto,
            CancellationToken cancellationToken = default);

        /// <summary>تأیید برگشت واقعی پول در بانک (فقط ادمین).</summary>
        Task<ReturnRequestDto> ConfirmRefundAsync(
            int returnRequestId,
            ConfirmReturnRefundDto dto,
            CancellationToken cancellationToken = default);
    }
}