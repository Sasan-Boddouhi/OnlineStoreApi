using Application.Entities;
using BusinessLogic.DTOs.Invoice;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces
{
    public interface IOrderService
    {
        // ایجاد سفارش خالی (بدون آیتم)
        Task<OrderDto> CreateEmptyOrderAsync(int customerId, string shippingFullName, string shippingAddress, string shippingPhone, string? idempotencyKey = null, string? shippingProvince = null, string? shippingCity = null, string? shippingPostalCode = null, string? customerNote = null, CancellationToken cancellationToken = default);

        // افزودن دسته‌ای آیتم‌ها به سفارش در یک مرحله
        Task<OrderDto> AddItemsToOrderAsync(int orderId, IEnumerable<AddOrderItemDto> itemsDto, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        // دریافت تمام سفارش‌های کاربر جاری
        Task<BusinessLogic.DTOs.Shared.PagedResult<OrderDto>> GetOrdersAsync(int userId, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);

        // دریافت جزئیات یک سفارش متعلق به کاربر جاری (یا ادمین)
        Task<OrderDetailsDto?> GetOrderDetailsAsync(int userId, int orderId, CancellationToken cancellationToken = default);

        // دریافت فهرست سفارش‌ها برای پنل ادمین با صفحه‌بندی و فیلتر وضعیت/تاریخ/تلفن/شماره سفارش (Batch 66)
        Task<PagedResult<OrderDto>> GetAdminOrdersAsync(
            OrderStatus? status,
            int pageNumber = 1,
            int pageSize = 20,
            DateTime? fromUtc = null,
            DateTime? toUtc = null,
            string? phoneNumber = null,
            string? orderNumber = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        // لغو سفارش (اگر امکان‌پذیر باشد)
        Task<OrderDto> CancelOrderAsync(int orderId, CancellationToken cancellationToken = default);

        // Phase 17 (Batch 112): ثبت ارسال سفارش توسط ادمین (تک‌فروشنده و چندفروشنده)
        Task<OrderDto> MarkShippedAsync(int orderId, ShipOrderRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        // Phase 3: تحویل سفارش و ساخت تسویهٔ فروشندگان (عملیات مدیریتی)
        Task<OrderDto> MarkDeliveredAsync(int orderId, CancellationToken cancellationToken = default);

        // Phase 9: مرجوعی سفارش تحویل‌شده
        Task<OrderDto> MarkReturnedAsync(int orderId, CancellationToken cancellationToken = default);
    }
}