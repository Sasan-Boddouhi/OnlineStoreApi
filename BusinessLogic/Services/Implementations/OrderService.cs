using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using Microsoft.EntityFrameworkCore;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Application.Common.Specifications;
using Application.Options;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace BusinessLogic.Services.Implementations;

public sealed class OrderService : IOrderService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ILogger<OrderService> _logger;
    private readonly ICurrentUserService _currentUserService;
    private readonly IInventoryService _inventoryService;
    private readonly IOrderReversalService _orderReversalService;
    private readonly ILedgerService _ledgerService;
    private readonly CommissionSettings _commissionSettings;
    private readonly PayoutSettings _payoutSettings;

    private static readonly Expression<Func<Order, OrderDto>> OrderProjection = o => new OrderDto
    {
        OrderId = o.OrderId,
        OrderDate = o.OrderDate,
        TotalAmount = o.TotalAmount,
        Status = o.Status,
        ShippingFullName = o.ShippingFullName,
        ShippingAddress = o.ShippingAddress,
        ShippingPhoneNumber = o.ShippingPhoneNumber,
        ShippingCost = o.ShippingCost,
        DiscountAmount = o.DiscountAmount
    };

    private static readonly Expression<Func<Order, OrderDetailsDto>> OrderDetailsProjection = o => new OrderDetailsDto
    {
        OrderId = o.OrderId,
        OrderDate = o.OrderDate,
        TotalAmount = o.TotalAmount,
        Status = o.Status,
        ShippingFullName = o.ShippingFullName,
        ShippingAddress = o.ShippingAddress,
        ShippingPhoneNumber = o.ShippingPhoneNumber,
        ShippingCost = o.ShippingCost,
        DiscountAmount = o.DiscountAmount,
        Items = o.OrderItems.Select(i => new OrderItemDto
        {
            OrderItemId = i.OrderItemId,
            ProductId = i.ProductId,
            VariantId = i.VariantId,
            ListingId = i.ListingId,
            ProductName = i.ProductName,
            VariantName = i.VariantName,
            ProductImageUrl = i.ProductImageUrl,
            SellerStoreName = i.SellerStoreName,
            Quantity = i.Quantity,
            UnitPrice = i.UnitPrice,
            TotalPrice = i.TotalPrice,
            Description = i.Description
        }).ToList(),
        InvoiceNumber = o.Invoice != null ? o.Invoice.InvoiceNumber : null,
        IsPaid = o.Invoice != null && o.Invoice.Status == InvoiceStatus.Paid
    };

    public OrderService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ILogger<OrderService> logger,
        ICurrentUserService currentUserService,
        IInventoryService inventoryService,
        IOrderReversalService orderReversalService,
        ILedgerService ledgerService,
        IOptions<CommissionSettings> commissionSettings,
        IOptions<PayoutSettings>? payoutSettings = null)
    {
        _unitOfWork = unitOfWork;
        _inventoryService = inventoryService;
        _orderReversalService = orderReversalService;
        _ledgerService = ledgerService;
        _commissionSettings = commissionSettings.Value;
        _payoutSettings = payoutSettings?.Value ?? new PayoutSettings();
        _mapper = mapper;
        _logger = logger;
        _currentUserService = currentUserService;
    }

    /// <summary>
    /// سفارش را فقط در صورتی برمی‌گرداند که متعلق به کاربر جاری باشد.
    /// در غیر این صورت NotFoundException پرتاب می‌شود تا وجود سفارش دیگران افشا نشود.
    /// </summary>
    private async Task<Order> GetOwnedOrderAsync(
        int orderId,
        CancellationToken cancellationToken,
        bool includeItems = false)
    {
        var userId = _currentUserService.GetCurrentUserId();

        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(
                new Spec<Customer>().Where(c => c.UserId == userId),
                cancellationToken);

        if (customer is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        // AsTracking: اگر سفارش قبلاً در همین DbContext ردیابی شده باشد، همان نمونه برگردد
        // تا Attach دوباره باعث Identity Conflict نشود.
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

    /// <summary>
    /// Batch 7 (F-17): ادمین/سوپرادمین می‌تواند هر سفارشی را لغو کند (پشتیبانی به‌جای مشتری)؛
    /// بقیه فقط سفارش خودشان را (<see cref="GetOwnedOrderAsync"/>) و برای سفارش دیگران 404 می‌گیرند.
    /// ادمین هم از گذارهای مجاز پرداخت و سفارش (مثلاً سفارش ارسال‌شده لغو نمی‌شود) عبور نمی‌کند.
    /// </summary>
    private async Task<(Order Order, bool IsAdmin)> GetCancellableOrderAsync(int orderId, CancellationToken cancellationToken)
    {
        // Batch 57 (F-21): تصمیم با مجوز orders.read است، نه نام نقش.
        var isAdmin = await _currentUserService.HasPermissionAsync(PermissionCodes.OrdersRead, cancellationToken);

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

    /// <summary>
    /// نرخ کمیسیون مؤثر: نرخ اختصاصی فروشنده (اگر مقدار دارد)، وگرنه نرخ پیش‌فرض پلتفرم.
    /// </summary>
    private async Task<decimal> ResolveCommissionRateAsync(int sellerId, CancellationToken cancellationToken)
    {
        var seller = await _unitOfWork.Repository<Seller>().GetByIdAsync(sellerId, cancellationToken);
        return seller?.CommissionRate ?? _commissionSettings.DefaultRate;
    }

    /// <summary>
    /// جمع هر گروه از آیتم‌های کامل سفارش محاسبه می‌شود تا وابسته به بارگذاری بودن
    /// مجموعهٔ Items داخل گروه نباشد.
    /// </summary>
    private static void RecalculateGroupSubTotals(Order order)
    {
        foreach (var group in order.SellerGroups)
            group.RecalculateSubTotal(order.OrderItems);
    }

    #region CreateEmptyOrder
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
            OrderDate = DateTime.UtcNow
        };

        await _unitOfWork.Repository<Order>().AddAsync(order, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        // Batch 62: شمارهٔ خوانا از شناسهٔ درج‌شده ساخته می‌شود (OS00000001).
        order.OrderNumber = $"OS{order.OrderId:D8}";
        _unitOfWork.Repository<Order>().Update(order);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Empty order created with ID {OrderId}", order.OrderId);
        return _mapper.Map<OrderDto>(order);
    }

    #endregion

    #region AddItemToOrder

    public async Task<OrderDto> AddItemToOrderAsync(
        int orderId,
        AddOrderItemDto itemDto,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Adding item to order {OrderId}", orderId);

        var order = await GetOwnedOrderAsync(orderId, cancellationToken, includeItems: true);

        if (order.Status != OrderStatus.Pending)
            throw new ConflictException("فقط سفارش‌های در انتظار قابل ویرایش هستند.", "ORDER_NOT_PENDING");

        // Phase 2 (D2/D5): قیمت از Listing خوانده می‌شود و موجودی از همان Listing کسر می‌گردد.
        // Phase 6: واریانت باید همراه Listing خوانده شود، وگرنه ProductId صفر ثبت می‌شود.
        var listing = await _unitOfWork.Repository<SellerProduct>()
            .FirstOrDefaultAsync(
                new Spec<SellerProduct>()
                    .Where(l => l.ListingId == itemDto.ListingId)
                    .Include(l => l.Variant)
                    .Include(l => l.Seller),
                cancellationToken);

        if (listing == null)
            throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

        var product = listing.Variant != null && listing.Variant.ProductId > 0
            ? await _unitOfWork.Repository<Product>().FirstOrDefaultAsync(
                new Spec<Product>()
                    .Where(p => p.ProductId == listing.Variant.ProductId)
                    .Include(p => p.Images),
                cancellationToken)
            : null;

        // Batch 6 (F-15): محصول یا واریانت حذف‌شده (غیرفعال) قابل خرید نیست.
        if (listing.Status != SellerProductStatus.Active || !IsCatalogEntryActive(listing, product))
            throw new ConflictException("این پیشنهاد فروش در حال حاضر قابل خرید نیست.", "LISTING_NOT_AVAILABLE");

        // Batch 45c: مقدار تابع واحد کالاست (نیم گوشی ممکن نیست؛ بیش از دو رقم اعشار رد می‌شود).
        OrderQuantity.EnsureValid(product.Unit, itemDto.Quantity);

        await _inventoryService.ReserveAsync(listing.ListingId, itemDto.Quantity, cancellationToken);

        // Phase 6 & M7.9: ProductId از مسیر واریانت گرفته می‌شود و مشخصات هم snapshot می‌شود.
        var item = new OrderItem(
            productId: listing.Variant?.ProductId ?? 0,
            quantity: itemDto.Quantity,
            unitPrice: listing.Price,
            description: itemDto.Description
        )
        {
            ListingId = listing.ListingId,
            VariantId = listing.VariantId,
            ProductName = product?.Name,
            VariantName = listing.Variant?.Name ?? listing.Variant?.Sku,
            ProductImageUrl = PrimaryImageUrl(product),
            SellerStoreName = listing.Seller?.StoreName
        };

        // Phase 3: آیتم‌های یک فروشنده در یک گروه جمع می‌شوند.
        var group = order.SellerGroups.FirstOrDefault(g => g.SellerId == listing.SellerId);
        if (group is null)
        {
            group = new OrderSellerGroup(
                listing.SellerId,
                await ResolveCommissionRateAsync(listing.SellerId, cancellationToken));

            order.SellerGroups.Add(group);
        }

        item.OrderSellerGroup = group;
        order.AddItem(item);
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

        _logger.LogInformation("Item added to order {OrderId}, new total: {TotalAmount}", order.OrderId, order.TotalAmount);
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

        // M7.12: Batch pre-fetch all listings, variants, sellers, and products to eliminate N+1 queries
        var listings = (await _unitOfWork.Repository<SellerProduct>()
            .ListAsync(
                new Spec<SellerProduct>()
                    .Where(l => listingIds.Contains(l.ListingId))
                    .Include(l => l.Variant)
                    .Include(l => l.Seller),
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

            // Batch 6 (F-15): همان قاعدهٔ CartService؛ محصول یا واریانت غیرفعال قابل خرید نیست.
            if (listing.Status != SellerProductStatus.Active ||
                listing.Seller == null ||
                listing.Seller.Status != SellerStatus.Approved ||
                !listing.Seller.IsActive ||
                !IsCatalogEntryActive(listing, product))
                throw new ConflictException("این پیشنهاد فروش در حال حاضر قابل خرید نیست.", "LISTING_NOT_AVAILABLE");

            // Batch 45c: همان قاعدهٔ مقدار افزودن تک‌قلم و سبد.
            OrderQuantity.EnsureValid(product.Unit, itemDto.Quantity);

            await _inventoryService.ReserveAsync(listing.ListingId, itemDto.Quantity, cancellationToken);

            var item = new OrderItem(
                productId: listing.Variant?.ProductId ?? 0,
                quantity: itemDto.Quantity,
                unitPrice: listing.Price,
                description: itemDto.Description
            )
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

    /// <summary>
    /// Batch 6 (F-15): واریانت و محصولِ پیشنهاد فروش باید فعال باشند.
    /// واریانت یا محصولِ لودنشده (null) هم قابل خرید شمرده نمی‌شود.
    /// </summary>
    private static bool IsCatalogEntryActive(SellerProduct listing, [NotNullWhen(true)] Product? product)
        => listing.Variant is { IsActive: true } && product is { IsActive: true };

    /// <summary>Batch 61: تصویر شاخص گالری همان تصویری است که روی اقلام سفارش snapshot می‌شود.</summary>
    private static string? PrimaryImageUrl(Product? product) =>
        product?.Images
            .OrderByDescending(i => i.IsPrimary)
            .ThenBy(i => i.SortOrder)
            .ThenBy(i => i.ProductImageId)
            .Select(i => i.Url)
            .FirstOrDefault();

    #endregion

    #region RemoveItemFromOrder

    public async Task<OrderDto> RemoveItemFromOrderAsync(
        int orderId,
        int orderItemId,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Removing item {OrderItemId} from order {OrderId}", orderItemId, orderId);

        var order = await GetOwnedOrderAsync(orderId, cancellationToken, includeItems: true);

        if (order.Status != OrderStatus.Pending)
            throw new ConflictException("فقط سفارش‌های در انتظار قابل ویرایش هستند.", "ORDER_NOT_PENDING");

        var item = order.OrderItems.FirstOrDefault(i => i.OrderItemId == orderItemId);
        if (item == null)
            throw new NotFoundException("آیتم مورد نظر در سفارش یافت نشد.", "ORDER_ITEM_NOT_FOUND");

        await _inventoryService.ReleaseAsync(item.ListingId, item.Quantity, cancellationToken);

        order.RemoveItem(item);
        RecalculateGroupSubTotals(order);

        // گروه بدون آیتم نباید باقی بماند (ایندکس یکتای (OrderId, SellerId) هم اجازهٔ تکرار نمی‌دهد).
        foreach (var emptyGroup in order.SellerGroups
                     .Where(g => !order.OrderItems.Any(i => ReferenceEquals(i.OrderSellerGroup, g)))
                     .ToList())
        {
            order.SellerGroups.Remove(emptyGroup);
            _unitOfWork.Repository<OrderSellerGroup>().Delete(emptyGroup);
        }

        _unitOfWork.Repository<Order>().Update(order);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return _mapper.Map<OrderDto>(order);
    }

    #endregion

    #region ConfirmOrder

    public async Task<OrderDto> ConfirmOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Confirming order {OrderId}", orderId);

        var order = await GetOwnedOrderAsync(orderId, cancellationToken, includeItems: true);

        order.Confirm();

        // Phase 3: کمیسیون در لحظهٔ تأیید قفل می‌شود (snapshot نرخ).
        foreach (var group in order.SellerGroups)
            group.ApplyCommission();

        _unitOfWork.Repository<Order>().Update(order);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return _mapper.Map<OrderDto>(order);
    }

    #endregion

    #region MarkDelivered

    /// <summary>
    /// Phase 3: تحویل سفارش و ساخت تسویهٔ فروشندگان.
    /// </summary>
    /// <remarks>
    /// این عملیات مدیریتی است و مالکیت مشتری را بررسی نمی‌کند؛
    /// مجوزدهی در لایهٔ Policy انجام می‌شود (AdminOnly).
    /// </remarks>
    public async Task<OrderDto> MarkDeliveredAsync(int orderId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Marking order {OrderId} as delivered", orderId);

        var spec = new Spec<Order>()
            .Where(o => o.OrderId == orderId)
            .Include(o => o.OrderItems)
            .Include(o => o.SellerGroups)
            .AsTracking();

        var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(spec, cancellationToken);
        if (order is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        // Batch 4 (F-02): همان گارد مسیر فروشنده — سفارش باید پرداخت‌شده و لغو/مرجوع/برگشت‌وجه‌نشده باشد.
        await OrderFulfilmentGuard.EnsureOrderIsPaidAsync(_unitOfWork, order, cancellationToken);

        if (order.Status != OrderStatus.Processing && order.Status != OrderStatus.Shipped)
            throw new ConflictException(
                "فقط سفارش در حال پردازش یا ارسال‌شده قابل تحویل است.", "ORDER_NOT_DELIVERABLE");

        // همهٔ بسته‌های باز باید پیش از تحویل ارسال شده باشند؛ پیش از هر تغییری بررسی می‌شود.
        var openGroups = order.SellerGroups
            .Where(g => g.Status != SellerGroupStatus.Delivered && g.Status != SellerGroupStatus.Cancelled)
            .ToList();

        foreach (var group in openGroups)
            OrderFulfilmentGuard.EnsureGroupCanBeDelivered(group);

        order.MarkDelivered();

        var now = DateTime.UtcNow;

        foreach (var group in openGroups)
            group.MarkDelivered(now);

        // Batch 51 (FIN-07): سهم فروشندهٔ هر بستهٔ تازه‌تحویل‌شده از «قابل پرداخت» به «آمادهٔ تسویه» می‌رود.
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

        _logger.LogInformation(
            "Order {OrderId} delivered; {Count} seller payouts created",
            orderId, order.SellerGroups.Count);

        return _mapper.Map<OrderDto>(order);
    }

    #endregion

    #region GetOrders
    public async Task<PagedResult<OrderDto>> GetOrdersAsync(
        int userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Retrieving orders for user {UserId}", userId);
        (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);

        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(
                new Spec<Customer>().Where(c => c.UserId == userId),
                cancellationToken);

        if (customer == null)
            return new PagedResult<OrderDto> { PageNumber = pageNumber, PageSize = pageSize };

        var spec = new Spec<Order>()
            .Where(o => o.Customer.UserId == userId)
            .OrderByDescending(o => o.OrderDate);

        var repository = _unitOfWork.Repository<Order>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var orders = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new PagedResult<OrderDto>
        {
            Items = _mapper.Map<List<OrderDto>>(orders),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    /// <summary>Batch 59: سقف ۱۰۰ برای هر صفحه؛ مقدار نامعتبر به پیش‌فرض برمی‌گردد.</summary>
    private static (int PageNumber, int PageSize) NormalizePage(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100));

    #endregion

    #region GetOrderDetails

    public async Task<OrderDetailsDto?> GetOrderDetailsAsync(
        int userId,
        int orderId,
        CancellationToken cancellationToken = default)
    {
        _logger.LogDebug(
            "Retrieving order details for user {UserId}, order {OrderId}",
            userId,
            orderId);

        // Batch 57 (F-21): خواندن هر سفارش با مجوز orders.read، نه با نام نقش.
        var isAdmin = await _currentUserService.HasPermissionAsync(PermissionCodes.OrdersRead, cancellationToken);

        Spec<Order> spec;
        if (isAdmin)
        {
            spec = new Spec<Order>()
                .Where(o => o.OrderId == orderId)
                .Include(o => o.OrderItems)
                .Include(o => o.Invoice)
                .Include(o => o.SellerGroups)
                .Include(o => o.Payments);
        }
        else
        {
            var customer = await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(
                    new Spec<Customer>().Where(c => c.UserId == userId),
                    cancellationToken);

            if (customer == null)
                return null;

            spec = new Spec<Order>()
                .Where(o => o.OrderId == orderId && o.Customer.UserId == userId)
                .Include(o => o.OrderItems)
                .Include(o => o.Invoice)
                .Include(o => o.SellerGroups)
                .Include(o => o.Payments);
        }

        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(spec, cancellationToken);

        if (order == null)
            return null;

        // Spec از ThenInclude پشتیبانی نمی‌کند؛ نام فروشنده‌ها جدا خوانده می‌شود و اقلام هر بسته
        // از OrderItems بارگذاری‌شده فیلتر می‌شوند.
        var sellerIds = order.SellerGroups.Select(g => g.SellerId).Distinct().ToList();
        var sellers = sellerIds.Count == 0
            ? new Dictionary<int, Seller>()
            : (await _unitOfWork.Repository<Seller>()
                .ListAsync(new Spec<Seller>().Where(s => sellerIds.Contains(s.SellerId)), cancellationToken))
                .ToDictionary(s => s.SellerId);

        var groups = order.SellerGroups
            .OrderBy(g => g.OrderSellerGroupId)
            .Select(g => new OrderGroupDto
            {
                OrderSellerGroupId = g.OrderSellerGroupId,
                SellerId = g.SellerId,
                SellerName = sellers.TryGetValue(g.SellerId, out var seller) ? seller.StoreName : string.Empty,
                Status = g.Status,
                CarrierName = g.CarrierName,
                TrackingNumber = g.TrackingNumber,
                ShippedAtUtc = g.ShippedAtUtc,
                DeliveredAtUtc = g.DeliveredAt,
                ShippingAmount = g.ShippingAmount,
                SubTotal = g.SubTotal,
                Items = order.OrderItems
                    .Where(i => i.OrderSellerGroupId == g.OrderSellerGroupId)
                    .OrderBy(i => i.OrderItemId)
                    .Select(MapOrderItem)
                    .ToList()
            })
            .ToList();

        var payment = order.Payments
            .OrderByDescending(p => p.State == PaymentState.Succeeded)
            .ThenByDescending(p => p.PaymentId)
            .Select(p => new OrderPaymentDto
            {
                PaymentId = p.PaymentId,
                State = p.State,
                PaidAtUtc = order.PaidAtUtc ?? p.LastStateChangedAtUtc,
                Reference = p.TransactionId
            })
            .FirstOrDefault();

        var latestDelivery = order.SellerGroups
            .Where(g => g.DeliveredAt.HasValue)
            .Select(g => g.DeliveredAt!.Value)
            .DefaultIfEmpty()
            .Max();

        DateTime? returnDeadline = latestDelivery != default
            && order.Status is not (OrderStatus.Cancelled or OrderStatus.Returned)
            ? latestDelivery.AddDays(7)
            : null;

        var canCancel = order.Status is OrderStatus.Pending or OrderStatus.Processing
            && !order.SellerGroups.Any(g => g.Status is SellerGroupStatus.Shipped
                or SellerGroupStatus.Delivered or SellerGroupStatus.Returned);

        return new OrderDetailsDto
        {
            OrderId = order.OrderId,
            OrderNumber = order.OrderNumber,
            OrderDate = order.OrderDate,
            TotalAmount = order.TotalAmount,
            Status = order.Status,
            ShippingFullName = order.ShippingFullName,
            ShippingAddress = order.ShippingAddress,
            ShippingPhoneNumber = order.ShippingPhoneNumber,
            ShippingProvince = order.ShippingProvince,
            ShippingCity = order.ShippingCity,
            ShippingPostalCode = order.ShippingPostalCode,
            CustomerNote = order.CustomerNote,
            PaidAtUtc = order.PaidAtUtc,
            CancelledAtUtc = order.CancelledAtUtc,
            ShippingCost = order.ShippingCost,
            DiscountAmount = order.DiscountAmount,
            Items = order.OrderItems.Select(MapOrderItem).ToList(),
            Groups = groups,
            Payment = payment,
            CanCancel = canCancel,
            CanRequestReturn = returnDeadline.HasValue && DateTime.UtcNow <= returnDeadline.Value,
            ReturnDeadlineUtc = returnDeadline,
            InvoiceNumber = order.Invoice?.InvoiceNumber,
            IsPaid = order.Invoice != null && order.Invoice.Status == InvoiceStatus.Paid
        };
    }

    private static OrderItemDto MapOrderItem(OrderItem i) => new()
    {
        OrderItemId = i.OrderItemId,
        ProductId = i.ProductId,
        VariantId = i.VariantId,
        ListingId = i.ListingId,
        ProductName = i.ProductName,
        VariantName = i.VariantName,
        ProductImageUrl = i.ProductImageUrl,
        SellerStoreName = i.SellerStoreName,
        Quantity = i.Quantity,
        UnitPrice = i.UnitPrice,
        TotalPrice = i.TotalPrice,
        Description = i.Description
    };

    public async Task<PagedResult<OrderDto>> GetAdminOrdersAsync(
        OrderStatus? status,
        int pageNumber = 1,
        int pageSize = 20,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        string? phoneNumber = null,
        string? orderNumber = null,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1) pageNumber = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 100) pageSize = 100;

        var from = fromUtc?.ToUniversalTime();
        var to = toUtc?.ToUniversalTime();
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new UnprocessableEntityException("بازهٔ تاریخ نامعتبر است؛ ابتدا باید پیش از پایان باشد.", "VALIDATION_ERROR");

        var spec = new Spec<Order>().OrderByDescending(o => o.OrderDate);
        if (status.HasValue)
            spec.Where(o => o.Status == status.Value);
        if (from.HasValue)
            spec.Where(o => o.OrderDate >= from.Value);
        if (to.HasValue)
            spec.Where(o => o.OrderDate <= to.Value);
        if (!string.IsNullOrWhiteSpace(phoneNumber))
        {
            // Batch 66: جست‌وجوی تلفن با همان شکل استاندارد 09… انجام می‌شود.
            var normalizedPhone = IranianPhoneNumber.NormalizeOrThrow(phoneNumber);
            spec.Where(o => o.ShippingPhoneNumber == normalizedPhone);
        }
        if (!string.IsNullOrWhiteSpace(orderNumber))
        {
            var number = orderNumber.Trim();
            spec.Where(o => o.OrderNumber == number);
        }

        var totalCount = await _unitOfWork.Repository<Order>().CountAsync(spec, cancellationToken);

        spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize);

        var orders = await _unitOfWork.Repository<Order>().ListAsync(spec, cancellationToken);

        return new PagedResult<OrderDto>
        {
            Items = _mapper.Map<List<OrderDto>>(orders),
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    #endregion

    #region CancelOrder

    /// <summary>
    /// لغو سفارش. Batch 41 (FIN-01، FIN-03): همهٔ اثرها (گروه‌ها، موجودی، سهمیهٔ کوپن، پرداخت‌های باز، درخواست
    /// برگشت وجه) در <see cref="IOrderReversalService"/> نوشته شده‌اند. پرداخت موفقِ سفارش لغوشده RefundPending
    /// می‌شود، نه Refunded: پول هنوز برنگشته است. مشتری پس از ارسال یا تحویل حتی یک بسته 409 ORDER_PARTLY_SHIPPED می‌گیرد.
    /// </summary>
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

    /// <summary>
    /// مرجوع کردن سفارش تحویل‌شده توسط ادمین. Batch 41 (FIN-01): از همان روال برگرداندن سفارش می‌گذرد؛ بسته‌ها
    /// Returned، موجودی آزاد، تسویه‌های Pending لغو، برای تسویه‌های Paid بدهی بازپس‌گیری ثبت و پرداخت موفق
    /// RefundPending می‌شود (پیش‌تر مرجوعی هیچ برگشت وجهی ثبت نمی‌کرد).
    /// </summary>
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

    #endregion
}