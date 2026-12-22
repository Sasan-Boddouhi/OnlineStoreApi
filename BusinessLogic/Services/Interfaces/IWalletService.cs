using Application.Entities;
using BusinessLogic.DTOs.Wallet;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 105): مدیریت کیف پول / اعتبار خرید مشتری.</summary>
public interface IWalletService
{
    Task<decimal> GetBalanceAsync(int userId, CancellationToken cancellationToken = default);
    Task<decimal> GetRefundedAmountForOrderAsync(int orderId, CancellationToken cancellationToken = default);
    Task<WalletSummaryDto> GetSummaryAsync(int userId, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<WalletTransactionDto> AdjustByAdminAsync(int targetUserId, AdjustWalletRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// کسر از کیف پول در همان تراکنش Checkout (ذخیره با فراخواننده است).
    /// </summary>
    Task<WalletTransaction> DebitForOrderInTransactionAsync(
        int userId,
        int orderId,
        decimal amountRial,
        string? note,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// بازگشت اعتبار کیف پول در همان تراکنش لغو/مرجوعی سفارش (idempotent با کلید یکتا، ذخیره با فراخواننده است).
    /// </summary>
    Task<WalletTransaction?> RefundOrderInTransactionAsync(
        int userId,
        int orderId,
        decimal amountRial,
        WalletTransactionType refundType,
        string? note,
        CancellationToken cancellationToken = default,
        string? deduplicationKey = null);

    /// <summary>Phase 18 (Batch 118): شارژ/بازگشت وجه غیرمتصل به سفارش عادی (مثل بازگشت وجه یا اضافه‌پرداخت خرید خارجی) در همان تراکنش.</summary>
    Task<WalletTransaction?> CreditInTransactionAsync(
        int userId,
        decimal amountRial,
        WalletTransactionType type,
        string deduplicationKey,
        string? reference = null,
        string? note = null,
        CancellationToken cancellationToken = default);
}