using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 84 — پیش‌فاکتور و نهایی‌سازی سفارش از سبد خرید؛ منطق سبد در <see cref="ICartService"/> است.
/// </summary>
public interface ICheckoutService
{
    /// <summary>
    /// پیش‌فاکتور سبد — همان مبالغ checkout (تخفیف، ارسال، قابل پرداخت) بدون ساخت سفارش،
    /// رزرو موجودی یا مصرف کوپن. برای مهمان هم کار می‌کند.
    /// </summary>
    Task<CartQuoteDto> QuoteAsync(int? userId, string? sessionId, CartQuoteRequest dto, CancellationToken cancellationToken = default);

    /// <summary>تبدیل سبد به سفارش: رزرو موجودی، ساخت گروه‌های فروشنده، پاک‌سازی سبد.</summary>
    Task<OrderDto> CheckoutAsync(int? userId, string? sessionId, CheckoutDto dto, CancellationToken cancellationToken = default);
}
