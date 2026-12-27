using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using AutoMapper;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 85 — عملیات چرخهٔ عمر سفارش (ایجاد، افزودن قلم، لغو، تحویل و مرجوعی).
/// </summary>
public sealed class OrderLifecycleService : IOrderLifecycleService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ILogger<OrderLifecycleService> _logger;
    private readonly ICurrentUserService _currentUserService;
    private readonly IInventoryService _inventoryService;
    private readonly IOrderReversalService _orderReversalService;
    private readonly ILedgerService _ledgerService;
    private readonly CommissionSettings _commissionSettings;
    private readonly PayoutSettings _payoutSettings;
    private readonly TimeProvider _timeProvider;
    private readonly IReceiptNumberGenerator? _receiptNumberGenerator;
    private readonly INotificationOutboxService? _outbox;

    public OrderLifecycleService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ILogger<OrderLifecycleService> logger,
        ICurrentUserService currentUserService,
        IInventoryService inventoryService,
        IOrderReversalService orderReversalService,
        ILedgerService ledgerService,
        IOptions<CommissionSettings> commissionSettings,
        IOptions<PayoutSettings>? payoutSettings = null,
        TimeProvider? timeProvider = null,
        IReceiptNumberGenerator? receiptNumberGenerator = null,
        INotificationOutboxService? outbox = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _logger = logger;
        _currentUserService = currentUserService;
        _inventoryService = inventoryService;
        _orderReversalService = orderReversalService;
        _ledgerService = ledgerService;
        _commissionSettings = commissionSettings.Value;
        _payoutSettings = payoutSettings?.Value ?? new PayoutSettings();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _receiptNumberGenerator = receiptNumberGenerator;
        _outbox = outbox;
    }

    public async Task<OrderDto> CreateEmptyOrderAsync(
        int customerId,
        string shippingFullName,
        string shippingAddress,
        string shippingPhone,
        string? idempotencyKey = null,
        string? shippingProvince = null,
        string? shippingCity = null,
        string? shippingPostalCode = null,
        string? customerNote = null,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Creating empty order for customer {CustomerId}", customerId);

        var customer = await _unitOfWork.Repository<Customer>().GetByIdAsync(customerId, cancellationToken);
        if (customer == null)
            throw new NotFoundException("مشتری یافت نشد.", "CUSTOMER_NOT_FOUND");

        var order = new Order
        {
            CustomerId = customerId,
            ShippingFullName = shippingFullName,
            ShippingAddress = shippingAddress,
            ShippingPhoneNumber = shippingPhone,
            ShippingProvince = shippingProvince,
            ShippingCity = shippingCity,
            ShippingPostalCode = shippingPostalCode,
            CustomerNote = customerNote,
            IdempotencyKey = idempotencyKey,
            OrderDate = _timeProvider.GetUtcNow().UtcDateTime
        };

        await _unitOfWork.Repository<Order>().AddAsync(order, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        order.OrderNumber = $"OS{order.OrderId:D8}";
        _unitOfWork.Repository<Order>().Update(order);
        var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
        if (historyRepo is not null)
        {
            await historyRepo.AddAsync(new OrderStatusHistory
            {
                OrderId = order.OrderId,
                FromStatus = null,
                ToStatus = OrderStatus.Pending,
                ChangedByUserId = customer.UserId,
                Note = "سفارش ثبت شد.",
                ChangedAtUtc = order.OrderDate
            }, cancellationToken);
        }
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Empty order created with ID {OrderId}", order.OrderId);
        return _mapper.Map<OrderDto>(order);
    }

    public async Task<OrderDto> AddItemsToOrderAsync(
        int orderId,
        IEnumerable<AddOrderItemDto> itemsDto,
        CancellationToken cancellationToken = default)
    {
        var order = await GetOwnedOrderAsync(orderId, cancellationToken, includeItems: true);

        if (order.Status != OrderStatus.Pending)
            throw new ConflictException("فقط سفارش‌های در انتظار قابل ویرایش هستند.", "ORDER_NOT_PENDING");

        var itemsList = itemsDto.ToList();
        var listingIds = itemsList.Select(i => i.ListingId).Distinct().ToList();

        var listings = (await _unitOfWork.Repository<SellerProduct>()
            .ListAsync(
                new Spec<SellerProduct>()
                    .Where(l => listingIds.Contains(l.ListingId))
                    .Include(l => l.Variant)
                    .Include(l => l.Seller)
                    .Include(l => l.PriceTiers),
                cancellationToken))
            .ToDictionary(l => l.ListingId);

        var productIds = listings.Values
            .Where(l => l.Variant != null && l.Variant.ProductId > 0)
            .Select(l => l.Variant!.ProductId)
            .Distinct()
            .ToList();

        var products = productIds.Count > 0
            ? (await _unitOfWork.Repository<Product>()
                .ListAsync(new Spec<Product>()
                    .Where(p => productIds.Contains(p.ProductId))
                    .Include(p => p.Images), cancellationToken))
                .ToDictionary(p => p.ProductId)
            : new Dictionary<int, Product>();

        var sellerIds = listings.Values.Select(l => l.SellerId).Distinct().ToList();
        var sellers = (await _unitOfWork.Repository<Seller>()
            .ListAsync(new Spec<Seller>().Where(s => sellerIds.Contains(s.SellerId)), cancellationToken))
            .ToDictionary(s => s.SellerId);

        foreach (var itemDto in itemsList)
        {
            if (!listings.TryGetValue(itemDto.ListingId, out var listing))
                throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

            var product = (listing.Variant != null && listing.Variant.ProductId > 0 && products.TryGetValue(listing.Variant.ProductId, out var prod))
                ? prod
                : null;

            if (listing.Status != SellerProductStatus.Active ||
                listing.Seller == null ||
                listing.Seller.Status != SellerStatus.Approved ||
                !listing.Seller.IsActive ||
                !IsCatalogEntryActive(listing, product))
                throw new ConflictException("این پیشنهاد فروش در حال حاضر قابل خرید نیست.", "LISTING_NOT_AVAILABLE");

            OrderQuantity.EnsureValid(product.Unit, itemDto.Quantity);

            await _inventoryService.ReserveAsync(listing.ListingId, itemDto.Quantity, cancellationToken);

            var item = new OrderItem(
                productId: listing.Variant?.ProductId ?? 0,
                quantity: itemDto.Quantity,
                unitPrice: listing.ResolveUnitPrice(itemDto.Quantity))
            {
                ListingId = listing.ListingId,
                VariantId = listing.VariantId,
                ProductName = product?.Name,
                VariantName = listing.Variant?.Name ?? listing.Variant?.Sku,
                ProductImageUrl = PrimaryImageUrl(product),
                SellerStoreName = listing.Seller?.StoreName
            };

            var group = order.SellerGroups.FirstOrDefault(g => g.SellerId == listing.SellerId);
            if (group is null)
            {
                var commissionRate = sellers.TryGetValue(listing.SellerId, out var sellerEntity) && sellerEntity.CommissionRate.HasValue
                    ? sellerEntity.CommissionRate.Value
                    : _commissionSettings.DefaultRate;

                group = new OrderSellerGroup(listing.SellerId, commissionRate);
                order.SellerGroups.Add(group);
            }

            item.OrderSellerGroup = group;
            order.AddItem(item);
        }

        RecalculateGroupSubTotals(order);
        _unitOfWork.Repository<Order>().Update(order);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException(
                "موجودی به‌طور هم‌زمان توسط درخواست دیگری تغییر کرد. لطفاً دوباره تلاش کنید.",
                "INVENTORY_CONCURRENCY");
        }

        _logger.LogInformation("Batch items added to order {OrderId}, new total: {TotalAmount}", order.OrderId, order.TotalAmount);
        return _mapper.Map<OrderDto>(order);
    }

    public async Task<OrderDto> MarkShippedAsync(int orderId, ShipOrderRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _logger.LogInformation("Marking order {OrderId} as shipped", orderId);

        var spec = new Spec<Order>()
            .Where(o => o.OrderId == orderId)
            .Include(o => o.OrderItems)
            .Include(o => o.SellerGroups)
            .AsTracking();

        var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(spec, cancellationToken);
        if (order is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        await OrderFulfilmentGuard.EnsureOrderIsPaidAsync(_unitOfWork, order, cancellationToken);

        List<OrderSellerGroup> targetGroups;
        if (request.OrderSellerGroupId.HasValue)
        {
            var matched = order.SellerGroups.FirstOrDefault(g => g.OrderSellerGroupId == request.OrderSellerGroupId.Value)
                ?? throw new NotFoundException("گروه سفارش یافت نشد.", "GROUP_NOT_FOUND");
            targetGroups = new List<OrderSellerGroup> { matched };
        }
        else
        {
            targetGroups = order.SellerGroups
                .Where(g => g.Status != SellerGroupStatus.Shipped
                            && g.Status != SellerGroupStatus.Delivered
                            && g.Status != SellerGroupStatus.Cancelled)
                .OrderBy(g => g.OrderSellerGroupId)
                .ToList();

            if (targetGroups.Count == 0)
                throw new ConflictException("بستهٔ قابل ارسالی برای این سفارش وجود ندارد.", "ORDER_NOT_SHIPPABLE");
        }

        foreach (var group in targetGroups)
            OrderFulfilmentGuard.EnsureGroupCanBeShipped(group);

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var group in targetGroups)
        {
            group.MarkShipped(request.CarrierName, request.TrackingNumber, now);
            _unitOfWork.Repository<OrderSellerGroup>().Update(group);

            if (_outbox is not null)
                await _outbox.EnqueueOrderShippedAsync(order, group, cancellationToken);
        }

        if (order.Status == OrderStatus.Processing
            && order.SellerGroups.Any(g => g.Status == SellerGroupStatus.Shipped)
            && order.SellerGroups.All(g => g.Status is SellerGroupStatus.Shipped or SellerGroupStatus.Delivered or SellerGroupStatus.Cancelled))
        {
            var prev = order.Status;
            order.MarkShipped();

            var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
            if (historyRepo is not null)
            {
                await historyRepo.AddAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = prev,
                    ToStatus = OrderStatus.Shipped,
                    ChangedByUserId = _currentUserService.TryGetCurrentUserId(),
                    Note = string.IsNullOrWhiteSpace(request.TrackingNumber)
                        ? "سفارش ارسال شد."
                        : $"سفارش ارسال شد (کد رهگیری: {request.TrackingNumber.Trim()}).",
                    ChangedAtUtc = now
                }, cancellationToken);
            }
        }

        _unitOfWork.Repository<Order>().Update(order);
        await OrderFulfilmentGuard.SaveAsync(_unitOfWork, Array.Empty<int>(), cancellationToken);

        _logger.LogInformation("Order {OrderId} shipped ({Count} groups)", orderId, targetGroups.Count);
        return _mapper.Map<OrderDto>(order);
    }

    public async Task<OrderDto> MarkDeliveredAsync(int orderId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Marking order {OrderId} as delivered", orderId);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var spec = new Spec<Order>()
                .Where(o => o.OrderId == orderId)
                .Include(o => o.OrderItems)
                .Include(o => o.SellerGroups)
                .AsTracking();

            var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(spec, cancellationToken);
            if (order is null)
                throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

            await OrderFulfilmentGuard.EnsureOrderIsPaidAsync(_unitOfWork, order, cancellationToken);

            if (order.Status != OrderStatus.Processing && order.Status != OrderStatus.Shipped)
                throw new ConflictException(
                    "فقط سفارش در حال پردازش یا ارسال‌شده قابل تحویل است.", "ORDER_NOT_DELIVERABLE");

            var openGroups = order.SellerGroups
                .Where(g => g.Status != SellerGroupStatus.Delivered && g.Status != SellerGroupStatus.Cancelled)
                .ToList();

            foreach (var group in openGroups)
                OrderFulfilmentGuard.EnsureGroupCanBeDelivered(group);

            var previousStatus = order.Status;
            order.MarkDelivered();

            var now = _timeProvider.GetUtcNow().UtcDateTime;

            var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
            if (historyRepo is not null)
            {
                await historyRepo.AddAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = previousStatus,
                    ToStatus = OrderStatus.Delivered,
                    ChangedByUserId = _currentUserService.TryGetCurrentUserId(),
                    Note = "سفارش تحویل داده شد.",
                    ChangedAtUtc = now
                }, cancellationToken);
            }

            foreach (var group in openGroups)
                group.MarkDelivered(now);

            // Phase 17 (Batch 110/114): در سفارش پرداخت در محل (COD)، وصول وجه در لحظهٔ تحویل کامل ثبت می‌شود.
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

                await _ledgerService.PostCodCollectedAsync(order, now, cancellationToken);

                if (_outbox is not null)
                    await _outbox.EnqueueOrderPaidAsync(order, order.TotalAmount, cancellationToken);
            }

            foreach (var group in openGroups)
                await _ledgerService.PostSellerGroupDeliveredAsync(group, cancellationToken);

            var payoutGroupIds = new List<int>();

            foreach (var group in order.SellerGroups.Where(g => g.Status == SellerGroupStatus.Delivered))
            {
                if (await OrderFulfilmentGuard.AddPayoutIfMissingAsync(_unitOfWork, group, order.OrderDate, now, _payoutSettings.HoldDays, cancellationToken))
                    payoutGroupIds.Add(group.OrderSellerGroupId);
            }

            _unitOfWork.Repository<Order>().Update(order);
            await OrderFulfilmentGuard.SaveAsync(_unitOfWork, payoutGroupIds, cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation("Order {OrderId} delivered; {Count} seller payouts created", orderId, order.SellerGroups.Count);
            return _mapper.Map<OrderDto>(order);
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

    public async Task<OrderDto> CancelOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Cancelling order {OrderId}", orderId);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var (order, isAdmin) = await GetCancellableOrderAsync(orderId, cancellationToken);

            await _orderReversalService.ReverseAsync(
                order,
                isAdmin ? OrderReversalKind.AdminCancel : OrderReversalKind.CustomerCancel,
                isAdmin ? "order cancelled by admin" : "order cancelled by customer",
                cancellationToken);

            _unitOfWork.Repository<Order>().Update(order);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            return _mapper.Map<OrderDto>(order);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    public async Task<OrderDto> MarkReturnedAsync(int orderId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Marking order {OrderId} as returned", orderId);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var spec = new Spec<Order>()
                .Where(o => o.OrderId == orderId)
                .Include(o => o.OrderItems)
                .Include(o => o.SellerGroups)
                .AsTracking();

            var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(spec, cancellationToken);
            if (order is null)
                throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

            await _orderReversalService.ReverseAsync(
                order, OrderReversalKind.AdminReturn, "order returned", cancellationToken);

            _unitOfWork.Repository<Order>().Update(order);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            return _mapper.Map<OrderDto>(order);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private async Task<Order> GetOwnedOrderAsync(
        int orderId,
        CancellationToken cancellationToken,
        bool includeItems = false)
    {
        var userId = _currentUserService.GetCurrentUserId();

        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId), cancellationToken);

        if (customer is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        var spec = new Spec<Order>()
            .Where(o => o.OrderId == orderId && o.CustomerId == customer.CustomerId)
            .AsTracking();

        if (includeItems)
            spec = spec.Include(o => o.OrderItems).Include(o => o.SellerGroups);

        var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(spec, cancellationToken);
        if (order is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        return order;
    }

    private async Task<(Order Order, bool IsAdmin)> GetCancellableOrderAsync(int orderId, CancellationToken cancellationToken)
    {
        // Phase 17 (Batch 112): فقط ادمین (admin.full) مجاز به لغو سفارش مشتریان دیگر است؛ orders.read فقط خواندنی است.
        var isAdmin = await _currentUserService.HasPermissionAsync(PermissionCodes.AdminFull, cancellationToken);
        if (!isAdmin)
            return (await GetOwnedOrderAsync(orderId, cancellationToken, includeItems: true), false);

        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(
                new Spec<Order>()
                    .Where(o => o.OrderId == orderId)
                    .Include(o => o.OrderItems)
                    .Include(o => o.SellerGroups)
                    .AsTracking(),
                cancellationToken);

        if (order is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        return (order, true);
    }

    private static void RecalculateGroupSubTotals(Order order)
    {
        foreach (var group in order.SellerGroups)
            group.RecalculateSubTotal(order.OrderItems);
    }

    private static bool IsCatalogEntryActive(SellerProduct listing, [NotNullWhen(true)] Product? product)
        => listing.Variant is { IsActive: true } && product is { IsActive: true };

    private static string? PrimaryImageUrl(Product? product) =>
        product?.Images
            .OrderByDescending(i => i.IsPrimary)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.ProductImageId)
            .Select(i => i.Url)
            .FirstOrDefault();
}