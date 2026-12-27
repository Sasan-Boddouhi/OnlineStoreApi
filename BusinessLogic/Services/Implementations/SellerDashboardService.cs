using Application.Common.Constants;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.DTOs.Dashboard;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 7 — داشبورد فروشنده.
///
/// اصول طراحی:
/// 1) هیچ عددی cache نمی‌شود؛ همه از دادهٔ واقعی سفارش‌ها محاسبه می‌شود تا کهنه نشود.
/// 2) فقط سفارش‌های پرداخت‌شده در فروش و درآمد حساب می‌شوند (Batch 4، F-33).
/// 3) دسترسی در سطح سرویس بررسی می‌شود، نه فقط در کنترلر — همان درس فاز ۴ (IDOR).
/// </summary>
public sealed class SellerDashboardService : ISellerDashboardService
{
    private const int DefaultLimit = 10;
    private const int MaxLimit = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<SellerDashboardService> _logger;
    private readonly PayoutSettings _payoutSettings;
    private readonly ILedgerService? _ledgerService;
    private readonly TimeProvider _timeProvider;
    private readonly INotificationOutboxService? _outbox;
    private readonly IReceiptNumberGenerator? _receiptNumberGenerator;

    public SellerDashboardService(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        ILogger<SellerDashboardService> logger,
        IOptions<PayoutSettings>? payoutSettings = null,
        ILedgerService? ledgerService = null,
        TimeProvider? timeProvider = null,
        INotificationOutboxService? outbox = null,
        IReceiptNumberGenerator? receiptNumberGenerator = null)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _logger = logger;
        _payoutSettings = payoutSettings?.Value ?? new PayoutSettings();
        _ledgerService = ledgerService;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _outbox = outbox;
        _receiptNumberGenerator = receiptNumberGenerator;
    }

    public async Task<SellerSalesSummaryDto> GetSalesSummaryAsync(
        int sellerId,
        DateTime? from,
        DateTime? to,
        CancellationToken cancellationToken = default)
    {
        await EnsureCanAccessAsync(sellerId, cancellationToken);

        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new BusinessException("بازهٔ زمانی نامعتبر است.", "INVALID_DATE_RANGE");

        // Phase 8 (R35): وقتی بازه داده می‌شود، فیلتر روی DeliveredAt است.
        // تفاوت مهم است: سفارشی که ماه پیش ثبت و این ماه تحویل شده،
        // در گزارش «فروش این ماه» باید بیاید — و با OrderDate نمی‌آمد.
        var filtered = from.HasValue || to.HasValue;
        var start = from ?? DateTime.MinValue;
        var end = to ?? DateTime.MaxValue;

        // Batch 4 (F-33) / Batch 114: سفارش‌های پرداخت‌شده از هر روش (درگاه، کیف پول، کارت‌به‌کارت تأییدشده، COD وصول‌شده).
        var groupQuery = _unitOfWork.Repository<OrderSellerGroup>()
            .Query()
            .Where(g => g.SellerId == sellerId
                     && (g.Order.Status == OrderStatus.Processing
                         || g.Order.Status == OrderStatus.Shipped
                         || g.Order.Status == OrderStatus.Delivered)
                     && (g.Order.PaidAtUtc != null || g.Order.Payments.Any(p => p.State == PaymentState.Succeeded)));

        if (from.HasValue)
            groupQuery = groupQuery.Where(g => g.DeliveredAt.HasValue && g.DeliveredAt.Value >= from.Value);

        if (to.HasValue)
            groupQuery = groupQuery.Where(g => g.DeliveredAt.HasValue && g.DeliveredAt.Value <= to.Value);

        var groupStats = await groupQuery
            .Select(g => new
            {
                g.OrderId,
                g.SubTotal,
                g.CommissionAmount,
                g.SellerPayable
            })
            .ToListAsync(cancellationToken);

        // Phase 8 (R37): داشبورد باید بگوید چقدر پرداخت شده و چقدر مانده.
        var payoutQuery = _unitOfWork.Repository<SellerPayout>()
            .Query()
            .Where(p => p.SellerId == sellerId);

        var payoutStats = await payoutQuery
            .Select(p => new { p.Status, p.Amount })
            .ToListAsync(cancellationToken);

        // Batch 44 (F-09): بدهی باز از تسویه‌های بعدی کسر می‌شود؛ داشبورد خالص قابل واریز را هم نشان می‌دهد.
        var openDebts = await _unitOfWork.Repository<SellerDebt>()
            .Query()
            .Where(d => d.SellerId == sellerId && !d.IsSettled)
            .Select(d => d.RemainingAmount)
            .ToListAsync(cancellationToken);
        var outstandingDebt = openDebts.Sum();
        var pendingGross = payoutStats.Where(p => p.Status == PayoutStatus.Pending).Sum(p => p.Amount);

        var summary = new SellerSalesSummaryDto
        {
            SellerId = sellerId,
            From = from,
            To = to,
            TotalSales = groupStats.Sum(g => g.SubTotal),
            TotalOrders = groupStats.Select(g => g.OrderId).Distinct().Count(),
            CommissionPaid = groupStats.Sum(g => g.CommissionAmount),
            NetEarnings = groupStats.Sum(g => g.SellerPayable),
            PaidEarnings = payoutStats.Where(p => p.Status == PayoutStatus.Paid).Sum(p => p.Amount),
            PendingPayouts = pendingGross,
            PendingPayoutsNet = Math.Max(0m, pendingGross - outstandingDebt),
            OutstandingDebt = outstandingDebt
        };

        _logger.LogInformation(
            "Dashboard summary for seller {SellerId}: orders={Orders}, sales={Sales}",
            sellerId, summary.TotalOrders, summary.TotalSales);

        return summary;
    }

    public async Task<PagedResult<TopProductDto>> GetTopProductsAsync(
        int sellerId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await EnsureCanAccessAsync(sellerId, cancellationToken);

        var (page, size) = NormalizePaging(pageNumber, pageSize);

        var query = _unitOfWork.Repository<OrderItem>()
            .Query()
            .Where(i => i.Listing.SellerId == sellerId && i.Order.Status == OrderStatus.Delivered)
            .GroupBy(i => i.VariantId ?? 0)
            .Select(g => new
            {
                VariantId = g.Key,
                QuantitySold = g.Sum(x => (double)x.Quantity),
                Revenue = g.Sum(x => (double)x.TotalPrice)
            })
            .OrderByDescending(x => x.QuantitySold)
            .ThenByDescending(x => x.Revenue);

        var totalCount = await query.CountAsync(cancellationToken);

        var pageRows = await query
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(cancellationToken);

        if (pageRows.Count == 0)
            return new PagedResult<TopProductDto> { Items = Array.Empty<TopProductDto>(), PageNumber = page, PageSize = size, TotalCount = totalCount };

        var variantIds = pageRows.Select(r => r.VariantId).Where(id => id > 0).ToList();

        // نام محصول یک سطح بالاتر از واریانت است، پس Include تک‌سطحی کافی است.
        var variants = variantIds.Count == 0
            ? new List<ProductVariant>()
            : (await _unitOfWork.Repository<ProductVariant>()
                .ListAsync(
                    new Spec<ProductVariant>()
                        .Where(v => variantIds.Contains(v.VariantId))
                        .Include(v => v.Product),
                    cancellationToken)).ToList();

        var rows = pageRows
            .Select(r =>
            {
                var variant = variants.FirstOrDefault(v => v.VariantId == r.VariantId);

                return new TopProductDto
                {
                    VariantId = r.VariantId,
                    ProductId = variant?.ProductId ?? 0,
                    ProductName = variant?.Product?.Name ?? string.Empty,
                    VariantName = variant?.Name,
                    QuantitySold = (decimal)r.QuantitySold,
                    Revenue = (decimal)r.Revenue
                };
            })
            .ToList();

        return new PagedResult<TopProductDto> { Items = rows, PageNumber = page, PageSize = size, TotalCount = totalCount };
    }

    public async Task<PagedResult<SellerRecentOrderDto>> GetRecentOrdersAsync(
        int sellerId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        await EnsureCanAccessAsync(sellerId, cancellationToken);

        var (page, size) = NormalizePaging(pageNumber, pageSize);

        var baseQuery = _unitOfWork.Repository<OrderItem>()
            .Query()
            .Where(i => i.Listing.SellerId == sellerId);

        var totalCount = await baseQuery.CountAsync(cancellationToken);

        if (totalCount == 0)
            return new PagedResult<SellerRecentOrderDto> { Items = Array.Empty<SellerRecentOrderDto>(), PageNumber = page, PageSize = size, TotalCount = totalCount };

        var recentItems = await baseQuery
            .OrderByDescending(i => i.Order.OrderDate)
            .ThenByDescending(i => i.OrderItemId)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(i => new
            {
                i.OrderId,
                i.OrderItemId,
                OrderDate = i.Order.OrderDate,
                OrderStatus = i.Order.Status,
                ProductName = i.Variant != null && i.Variant.Product != null ? i.Variant.Product.Name : (i.Product != null ? i.Product.Name : string.Empty),
                VariantName = i.Variant != null ? i.Variant.Name : null,
                i.Quantity,
                i.UnitPrice,
                LineTotal = i.TotalPrice
            })
            .ToListAsync(cancellationToken);

        var rows = recentItems.Select(i => new SellerRecentOrderDto
        {
            OrderId = i.OrderId,
            OrderItemId = i.OrderItemId,
            OrderDate = i.OrderDate,
            OrderStatus = i.OrderStatus,
            ProductName = i.ProductName,
            VariantName = i.VariantName,
            Quantity = i.Quantity,
            UnitPrice = i.UnitPrice,
            LineTotal = i.LineTotal
        }).ToList();

        return new PagedResult<SellerRecentOrderDto> { Items = rows, PageNumber = page, PageSize = size, TotalCount = totalCount };
    }

    /// <summary>
    /// صفحه و اندازهٔ صفحه را در بازهٔ مجاز نگه می‌دارد.
    /// سقف لازم است تا کسی با pageSize=1000000 سرور را زمین نزند.
    /// </summary>
    private static (int Page, int Size) NormalizePaging(int pageNumber, int pageSize)
    {
        var page = pageNumber <= 0 ? 1 : pageNumber;
        var size = pageSize <= 0 ? DefaultLimit : Math.Min(pageSize, MaxLimit);

        return (page, size);
    }

    /// <summary>
    /// ادمین همه را می‌بیند؛ فروشنده فقط دادهٔ خودش.
    /// بررسی در سرویس انجام می‌شود تا حتی اگر کنترلر جدیدی اضافه شد، محافظت از دست نرود.
    /// </summary>
    private async Task EnsureCanAccessAsync(int sellerId, CancellationToken cancellationToken)
    {
        // Batch 57 (F-21): دسترسی به داشبورد/عملیات هر فروشنده با مجوز seller.manage، نه نام نقش.
        if (await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken))
            return;

        var userId = _currentUser.TryGetCurrentUserId();
        if (userId is null)
            throw new ForbiddenException("دسترسی به داشبورد فروشنده مجاز نیست.", "DASHBOARD_FORBIDDEN");

        var seller = await _unitOfWork.Repository<Seller>().GetByIdAsync(sellerId, cancellationToken);

        if (seller is null)
            throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

        if (seller.UserId != userId.Value)
            throw new ForbiddenException("این داشبورد متعلق به فروشندهٔ دیگری است.", "DASHBOARD_FORBIDDEN");
    }

    public async Task<SellerOrderDetailsDto> GetSellerOrderDetailsAsync(
        int orderId,
        CancellationToken cancellationToken = default)
    {
        var isAdmin = await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken);

        var userId = _currentUser.TryGetCurrentUserId();
        if (userId is null)
            throw new UnauthorizedException("کاربر شناسایی نشد.", "UNAUTHENTICATED");

        Seller? seller = null;
        if (!isAdmin)
        {
            seller = await _unitOfWork.Repository<Seller>()
                .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.UserId == userId.Value), cancellationToken);

            if (seller is null)
                throw new ForbiddenException("کاربر جاری فروشنده نیست.", "NOT_A_SELLER");
        }

        var spec = new Spec<OrderSellerGroup>()
            .Where(g => g.OrderId == orderId)
            .Include(g => g.Order)
            .Include(g => g.Items);

        if (!isAdmin)
            spec.Where(g => g.SellerId == seller!.SellerId);

        var group = await _unitOfWork.Repository<OrderSellerGroup>().FirstOrDefaultAsync(spec, cancellationToken);
        if (group is null)
            throw new NotFoundException("سفارشی برای این فروشنده یافت نشد.", "ORDER_NOT_FOUND");

        return MapSellerOrderDetails(group);
    }

    public async Task<SellerOrderDetailsDto> ShipSellerGroupAsync(
        int orderId,
        int groupId,
        ShipSellerGroupRequest request,
        CancellationToken cancellationToken = default)
    {
        var isAdmin = await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken);

        var userId = _currentUser.TryGetCurrentUserId();
        if (userId is null)
            throw new UnauthorizedException("کاربر شناسایی نشد.", "UNAUTHENTICATED");

        Seller? seller = null;
        if (!isAdmin)
        {
            seller = await _unitOfWork.Repository<Seller>()
                .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.UserId == userId.Value), cancellationToken);

            if (seller is null)
                throw new ForbiddenException("کاربر جاری فروشنده نیست.", "NOT_A_SELLER");
        }

        var spec = new Spec<OrderSellerGroup>()
            .Where(g => g.OrderId == orderId && g.OrderSellerGroupId == groupId)
            .Include(g => g.Order)
            .Include(g => g.Items)
            .AsTracking();

        if (!isAdmin)
            spec.Where(g => g.SellerId == seller!.SellerId);

        var group = await _unitOfWork.Repository<OrderSellerGroup>().FirstOrDefaultAsync(spec, cancellationToken);
        if (group is null)
            throw new NotFoundException("گروه سفارش یافت نشد.", "GROUP_NOT_FOUND");

        // Batch 4 (F-02): فقط بستهٔ سفارش پرداخت‌شده و در حال پردازش ارسال می‌شود.
        await OrderFulfilmentGuard.EnsureOrderIsPaidAsync(_unitOfWork, group.Order, cancellationToken);
        OrderFulfilmentGuard.EnsureGroupCanBeShipped(group);

        group.MarkShipped(request.CarrierName, request.TrackingNumber, _timeProvider.GetUtcNow().UtcDateTime);
        _unitOfWork.Repository<OrderSellerGroup>().Update(group);

        var orderSpec = new Spec<Order>()
            .Where(o => o.OrderId == orderId)
            .Include(o => o.SellerGroups)
            .AsTracking();

        var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(orderSpec, cancellationToken);
        if (order != null && order.SellerGroups.All(g => g.Status == SellerGroupStatus.Shipped))
        {
            var prev = order.Status;
            order.MarkShipped();
            _unitOfWork.Repository<Order>().Update(order);
            var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
            if (historyRepo is not null)
            {
                await historyRepo.AddAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = prev,
                    ToStatus = OrderStatus.Shipped,
                    ChangedByUserId = _currentUser.TryGetCurrentUserId(),
                    Note = string.IsNullOrWhiteSpace(request.TrackingNumber)
                        ? "سفارش ارسال شد."
                        : $"سفارش ارسال شد (کد رهگیری: {request.TrackingNumber.Trim()}).",
                    ChangedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
                }, cancellationToken);
            }
        }

        if (_outbox is not null)
            await _outbox.EnqueueOrderShippedAsync(group.Order, group, cancellationToken);

        await OrderFulfilmentGuard.SaveAsync(_unitOfWork, Array.Empty<int>(), cancellationToken);

        return MapSellerOrderDetails(group);
    }

    public async Task<SellerOrderDetailsDto> DeliverSellerGroupAsync(
        int orderId,
        int groupId,
        CancellationToken cancellationToken = default)
    {
        var isAdmin = await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken);

        var userId = _currentUser.TryGetCurrentUserId();
        if (userId is null)
            throw new UnauthorizedException("کاربر شناسایی نشد.", "UNAUTHENTICATED");

        Seller? seller = null;
        if (!isAdmin)
        {
            seller = await _unitOfWork.Repository<Seller>()
                .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.UserId == userId.Value), cancellationToken);

            if (seller is null)
                throw new ForbiddenException("کاربر جاری فروشنده نیست.", "NOT_A_SELLER");
        }

        var spec = new Spec<OrderSellerGroup>()
            .Where(g => g.OrderId == orderId && g.OrderSellerGroupId == groupId)
            .Include(g => g.Order)
            .Include(g => g.Items)
            .AsTracking();

        if (!isAdmin)
            spec.Where(g => g.SellerId == seller!.SellerId);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var group = await _unitOfWork.Repository<OrderSellerGroup>().FirstOrDefaultAsync(spec, cancellationToken);
            if (group is null)
                throw new NotFoundException("گروه سفارش یافت نشد.", "GROUP_NOT_FOUND");

            // Phase 17 (Batch 114): فروشنده نباید بتواند وصول وجه سفارش پرداخت در محل (COD) را بدون تأیید ادمین ثبت کند.
            if (!isAdmin && group.Order.PaymentMethod == OrderPaymentMethod.CashOnDelivery)
                throw new ForbiddenException("تأیید تحویل و وصول وجه سفارش‌های پرداخت در محل (COD) فقط توسط ادمین انجام می‌شود.", "FORBIDDEN");

            // Batch 4 (F-02): تحویل و ساخت تسویه فقط برای سفارش پرداخت‌شده‌ای که لغو/مرجوع/برگشت وجه نشده است.
            await OrderFulfilmentGuard.EnsureOrderIsPaidAsync(_unitOfWork, group.Order, cancellationToken);

            if (group.Status == SellerGroupStatus.Delivered)
                throw new ConflictException("این بسته قبلاً تحویل شده است.", "GROUP_ALREADY_DELIVERED");

            if (group.Status == SellerGroupStatus.Cancelled)
                throw new ConflictException("بسته لغوشده قابل تحویل نیست.", "GROUP_CANCELLED");

            // تحویل فقط پس از ارسال.
            OrderFulfilmentGuard.EnsureGroupCanBeDelivered(group);

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            group.MarkDelivered(now);
            _unitOfWork.Repository<OrderSellerGroup>().Update(group);

            var orderSpec = new Spec<Order>()
                .Where(o => o.OrderId == orderId)
                .Include(o => o.SellerGroups)
                .AsTracking();

            var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(orderSpec, cancellationToken);
            var allDelivered = order != null && order.SellerGroups.All(g => g.Status == SellerGroupStatus.Delivered);
            var payoutGroupIds = new List<int>();

            // Phase 17 (Batch 111): برای سفارش COD هنوز وصول‌نشده، تا تحویل کامل و ثبت وصول وجه، تسویه/سند تحویل فروشنده ایجاد نمی‌شود.
            var isUnpaidCod = (order ?? group.Order).PaymentMethod == OrderPaymentMethod.CashOnDelivery
                              && !(order ?? group.Order).PaidAtUtc.HasValue;

            if (allDelivered && order != null)
            {
                var prev = order.Status;
                order.MarkDelivered();

                // Phase 17 (Batch 110/111/114): در سفارش پرداخت در محل (COD)، وصول وجه پیش از ثبت سند تحویل و ایجاد تسویه فروشندگان انجام می‌شود.
                if (order.PaymentMethod == OrderPaymentMethod.CashOnDelivery && !order.PaidAtUtc.HasValue)
                {
                    order.MarkPaid(now);
                    var receipt = await PaymentSupport.EnsureInvoiceAsync(
                        _unitOfWork, _receiptNumberGenerator, _timeProvider, order, cancellationToken, saveChanges: false);
                    if (receipt.Status != InvoiceStatus.Paid)
                    {
                        receipt.MarkAsPaid(now);
                        _unitOfWork.Repository<Invoice>().Update(receipt);
                    }

                    if (_ledgerService is not null)
                        await _ledgerService.PostCodCollectedAsync(order, now, cancellationToken);

                    if (_outbox is not null)
                        await _outbox.EnqueueOrderPaidAsync(order, order.TotalAmount, cancellationToken);

                    // اکنون که وجه وصول شده است، سند تحویل و تسویهٔ همهٔ بسته‌های تحویل‌شده (شامل بسته‌های تحویل‌شدهٔ قبلی) ثبت می‌شود.
                    // Phase 17 (Batch 116): ثبت سند تحویل دفتر مالی مستقل از ساخت SellerPayout (در SingleVendor برای فروشندهٔ پیش‌فرض payout ساخته نمی‌شود).
                    foreach (var deliveredGroup in order.SellerGroups.OrderBy(g => g.OrderSellerGroupId))
                    {
                        if (_ledgerService is not null)
                            await _ledgerService.PostSellerGroupDeliveredAsync(deliveredGroup, cancellationToken);

                        if (await OrderFulfilmentGuard.AddPayoutIfMissingAsync(
                                _unitOfWork, deliveredGroup, order.OrderDate, now, _payoutSettings.HoldDays, cancellationToken))
                        {
                            payoutGroupIds.Add(deliveredGroup.OrderSellerGroupId);
                        }
                    }
                }
                else
                {
                    if (_ledgerService is not null)
                        await _ledgerService.PostSellerGroupDeliveredAsync(group, cancellationToken);

                    if (await OrderFulfilmentGuard.AddPayoutIfMissingAsync(
                            _unitOfWork, group, order.OrderDate, now, _payoutSettings.HoldDays, cancellationToken))
                    {
                        payoutGroupIds.Add(group.OrderSellerGroupId);
                    }
                }

                _unitOfWork.Repository<Order>().Update(order);
                var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
                if (historyRepo is not null)
                {
                    await historyRepo.AddAsync(new OrderStatusHistory
                    {
                        OrderId = order.OrderId,
                        FromStatus = prev,
                        ToStatus = OrderStatus.Delivered,
                        ChangedByUserId = _currentUser.TryGetCurrentUserId(),
                        Note = "سفارش تحویل مشتری شد.",
                        ChangedAtUtc = now
                    }, cancellationToken);
                }
            }
            else if (!isUnpaidCod)
            {
                // Batch 51 (FIN-07): انتقال سهم فروشنده به «آمادهٔ تسویه» در همان تراکنش تحویل.
                if (_ledgerService is not null)
                    await _ledgerService.PostSellerGroupDeliveredAsync(group, cancellationToken);

                if (await OrderFulfilmentGuard.AddPayoutIfMissingAsync(
                        _unitOfWork, group, group.Order.OrderDate, now, _payoutSettings.HoldDays, cancellationToken))
                {
                    payoutGroupIds.Add(group.OrderSellerGroupId);
                }
            }

            await OrderFulfilmentGuard.SaveAsync(
                _unitOfWork,
                payoutGroupIds,
                cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            return MapSellerOrderDetails(group);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }
    }

    private static SellerOrderDetailsDto MapSellerOrderDetails(OrderSellerGroup group) => new()
    {
        OrderId = group.OrderId,
        OrderSellerGroupId = group.OrderSellerGroupId,
        OrderDate = group.Order.OrderDate,
        OrderStatus = group.Order.Status,
        GroupStatus = group.Status,
        ShippingFullName = group.Order.ShippingFullName,
        ShippingAddress = group.Order.ShippingAddress,
        ShippingPhoneNumber = group.Order.ShippingPhoneNumber,
        SubTotal = group.SubTotal,
        CommissionAmount = group.CommissionAmount,
        SellerPayable = group.SellerPayable,
        TrackingNumber = group.TrackingNumber,
        CarrierName = group.CarrierName,
        ShippedAtUtc = group.ShippedAtUtc,
        Items = group.Items.Select(i => new SellerOrderItemDto
        {
            OrderItemId = i.OrderItemId,
            ProductId = i.ProductId,
            VariantId = i.VariantId,
            ListingId = i.ListingId,
            ProductName = i.ProductName ?? string.Empty,
            VariantName = i.VariantName,
            ProductImageUrl = i.ProductImageUrl,
            Quantity = i.Quantity,
            UnitPrice = i.UnitPrice,
            TotalPrice = i.TotalPrice
        }).ToList()
    };
}