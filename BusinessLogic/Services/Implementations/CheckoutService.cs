using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using AutoMapper;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.DTOs.Pricing;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 84 — پیش‌فاکتور سبد و تبدیل آن به سفارش (جداشده از <see cref="CartService"/>).
/// </summary>
public sealed class CheckoutService : ICheckoutService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<CheckoutService> _logger;
    private readonly IInventoryService _inventoryService;
    private readonly IOrderLifecycleService _orderService;
    private readonly IMapper _mapper;
    private readonly IPricingService _pricingService;
    private readonly PaymentGatewaySettings _gatewaySettings;
    private readonly CommissionSettings _commissionSettings;
    private readonly TimeProvider _timeProvider;
    private readonly IStoreSettingsService? _storeSettingsService;
    private readonly IWalletService? _walletService;
    private readonly ILedgerService? _ledgerService;
    private readonly IReceiptNumberGenerator? _receiptNumberGenerator;
    private readonly INotificationOutboxService? _outbox;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public CheckoutService(
        IUnitOfWork unitOfWork,
        ILogger<CheckoutService> logger,
        IInventoryService inventoryService,
        IOrderLifecycleService orderService,
        IMapper mapper,
        IPricingService pricingService,
        IOptions<PaymentGatewaySettings> gatewaySettings,
        IOptions<CommissionSettings> commissionSettings,
        TimeProvider? timeProvider = null,
        IStoreSettingsService? storeSettingsService = null,
        IWalletService? walletService = null,
        ILedgerService? ledgerService = null,
        IReceiptNumberGenerator? receiptNumberGenerator = null,
        INotificationOutboxService? outbox = null)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
        _inventoryService = inventoryService;
        _orderService = orderService;
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _pricingService = pricingService;
        _gatewaySettings = gatewaySettings.Value;
        _commissionSettings = commissionSettings.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _storeSettingsService = storeSettingsService;
        _walletService = walletService;
        _ledgerService = ledgerService;
        _receiptNumberGenerator = receiptNumberGenerator;
        _outbox = outbox;
    }

    public async Task<CartQuoteDto> QuoteAsync(
        int? userId,
        string? sessionId,
        CartQuoteRequest dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var cart = await CartSupport.FindCartAsync(_unitOfWork, userId, sessionId, tracking: false, cancellationToken);

        if (cart is null || cart.Items.Count == 0)
            throw new BusinessException("سبد خرید خالی است.", "CART_EMPTY");

        var listings = await LoadAndValidateItemsAsync(cart, cancellationToken);

        var customerId = userId.HasValue
            ? (await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId.Value), cancellationToken))?.CustomerId
            : null;

        var cartItemsTotal = cart.Items.Sum(i => RialMoney.LineTotal(i.Quantity, listings[i.ListingId].ResolveUnitPrice(i.Quantity)));
        var weightsBySeller = CalculateWeightsBySellerGrams(cart, listings);
        var shippingBySeller = await ResolveShippingFeesBySellerAsync(
            dto.ShippingMethodId,
            dto.ProvinceId,
            weightsBySeller,
            cartItemsTotal,
            cancellationToken);
        var coupon = await ResolveCouponAsync(dto.CouponCode, customerId, cart, listings, cancellationToken);

        var groups = cart.Items
            .GroupBy(i => listings[i.ListingId].SellerId)
            .Select(g =>
            {
                var subTotal = g.Sum(i => RialMoney.LineTotal(i.Quantity, listings[i.ListingId].ResolveUnitPrice(i.Quantity)));
                var rate = listings[g.First().ListingId].Seller?.CommissionRate ?? _commissionSettings.DefaultRate;
                decimal? eligibleSubTotal = coupon?.EligibleBySeller is not null
                    ? coupon.EligibleBySeller.GetValueOrDefault(g.Key, 0m)
                    : null;
                var shippingOverride = shippingBySeller.GetValueOrDefault(g.Key, 0m);
                return new PricingGroupInput(g.Key, subTotal, rate, eligibleSubTotal, shippingOverride);
            })
            .ToList();

        var pricing = _pricingService.Calculate(new PricingRequest(
            groups,
            0m,
            coupon?.Pricing,
            _gatewaySettings.MinimumAmountRial));

        var cartDto = await CartSupport.MapCartAsync(_unitOfWork, _mapper, cart, cancellationToken, listings);

        var walletBalance = userId.HasValue && _walletService is not null
            ? await _walletService.GetBalanceAsync(userId.Value, cancellationToken)
            : 0m;
        var quotePaymentMethod = dto.PaymentMethod ?? OrderPaymentMethod.OnlineGateway;
        if (!Enum.IsDefined(quotePaymentMethod))
            throw new UnprocessableEntityException("روش پرداخت معتبر نیست.", "VALIDATION_ERROR");

        var useWalletForQuote = dto.UseWalletBalance || quotePaymentMethod == OrderPaymentMethod.Wallet;
        var walletDeduction = useWalletForQuote
            ? ComputeWalletDeduction(
                pricing.PayableTotal,
                walletBalance,
                _gatewaySettings.MinimumAmountRial,
                enforceGatewayMinimum: quotePaymentMethod == OrderPaymentMethod.OnlineGateway)
            : 0m;

        return new CartQuoteDto
        {
            CartId = cart.CartId,
            Items = cartDto.Items,
            TotalItems = cartDto.TotalItems,
            ItemsTotal = pricing.ItemsTotal,
            DiscountAmount = pricing.DiscountAmount,
            DiscountCappedByMinimumPayable = pricing.DiscountCappedByMinimumPayable,
            ShippingTotal = pricing.ShippingTotal,
            PayableTotal = pricing.PayableTotal,
            WalletBalanceRial = walletBalance,
            WalletDeductionRial = walletDeduction,
            GatewayPayableRial = Math.Max(0m, pricing.PayableTotal - walletDeduction),
            ShippingMethodId = dto.ShippingMethodId,
            CouponCode = coupon?.Entity.Code,
            CouponApplied = coupon is not null,
            Groups = pricing.Groups.Select(g => new CartQuoteGroupDto
            {
                SellerId = g.SellerId,
                SellerStoreName = listings.Values.FirstOrDefault(l => l.SellerId == g.SellerId)?.Seller?.StoreName ?? string.Empty,
                SubTotal = g.SubTotal,
                DiscountAmount = g.DiscountAmount,
                ShippingAmount = g.ShippingAmount
            }).ToList()
        };
    }

    public async Task<OrderDto> CheckoutAsync(
        int? userId,
        string? sessionId,
        CheckoutDto dto,
        CancellationToken cancellationToken = default)
    {
        if (!userId.HasValue)
            throw new UnauthorizedException(
                "برای نهایی‌کردن سفارش باید وارد حساب کاربری شوید.",
                "CHECKOUT_REQUIRES_LOGIN");

        var idempotencyKey = NormalizeIdempotencyKey(dto.IdempotencyKey);
        var (shippingFullName, shippingAddress, shippingProvince, shippingCity, shippingPostalCode, resolvedProvinceId) =
            await ResolveShippingInfoAsync(userId.Value, dto, cancellationToken);
        var shippingPhone = IranianPhoneNumber.NormalizeOrThrow(dto.ShippingPhoneNumber);

        var customer = await GetOrProvisionCustomerAsync(userId.Value, cancellationToken);

        // Phase 17 (Batch 108): اعتبارسنجی روش پرداخت انتخاب‌شده پیش از بازکردن تراکنش.
        var requestedMethod = dto.PaymentMethod;
        if (!Enum.IsDefined(requestedMethod))
            throw new UnprocessableEntityException("روش پرداخت معتبر نیست.", "VALIDATION_ERROR");

        if (requestedMethod is OrderPaymentMethod.CashOnDelivery or OrderPaymentMethod.BankTransfer)
        {
            var settings = _storeSettingsService is null
                ? null
                : await _storeSettingsService.GetSettingsAsync(cancellationToken);

            if (requestedMethod == OrderPaymentMethod.CashOnDelivery && settings?.EnableCod != true)
                throw new ConflictException("پرداخت در محل در این فروشگاه فعال نیست.", "COD_DISABLED");

            if (requestedMethod == OrderPaymentMethod.BankTransfer && settings?.EnableBankTransfer != true)
                throw new ConflictException("پرداخت کارت‌به‌کارت در این فروشگاه فعال نیست.", "BANK_TRANSFER_DISABLED");
        }

        var useWallet = dto.UseWalletBalance || requestedMethod == OrderPaymentMethod.Wallet;

        // بررسی idempotency پیش از کنترل خالی‌بودن سبد (M7.13)
        if (idempotencyKey is not null)
        {
            var existingOrder = await FindExistingIdempotentOrderAsync(customer.CustomerId, idempotencyKey, cancellationToken);
            if (existingOrder is not null)
            {
                _logger.LogInformation(
                    "Idempotent checkout replay for key {Key}, order {OrderId}",
                    idempotencyKey,
                    existingOrder.OrderId);
                return _mapper.Map<OrderDto>(existingOrder);
            }
        }

        var cart = await CartSupport.FindCartAsync(_unitOfWork, userId, null, tracking: true, cancellationToken);
        if (cart is null || cart.Items.Count == 0)
            throw new BusinessException("سبد خرید خالی است.", "CART_EMPTY");

        var listings = await LoadAndValidateItemsAsync(cart, cancellationToken);
        var cartItemsTotal = cart.Items.Sum(i => RialMoney.LineTotal(i.Quantity, listings[i.ListingId].ResolveUnitPrice(i.Quantity)));
        var weightsBySeller = CalculateWeightsBySellerGrams(cart, listings);
        var shippingBySeller = await ResolveShippingFeesBySellerAsync(
            dto.ShippingMethodId,
            resolvedProvinceId,
            weightsBySeller,
            cartItemsTotal,
            cancellationToken);
        var coupon = await ResolveCouponAsync(dto.CouponCode, customer.CustomerId, cart, listings, cancellationToken);
        var couponEntity = coupon?.Entity;
        var pricingCoupon = coupon?.Pricing;
        int? couponId = couponEntity?.CouponId;

        await _unitOfWork.BeginTransactionAsync(cancellationToken);

        OrderDto result;
        int orderId;

        try
        {
            var created = await _orderService.CreateEmptyOrderAsync(
                customer.CustomerId,
                shippingFullName,
                shippingAddress,
                shippingPhone,
                idempotencyKey,
                shippingProvince,
                shippingCity,
                shippingPostalCode,
                dto.CustomerNote,
                cancellationToken);

            orderId = created.OrderId;
            result = created;

            var itemsDto = cart.Items
                .OrderBy(i => i.CartItemId)
                .Select(item => new AddOrderItemDto { ListingId = item.ListingId, Quantity = item.Quantity });

            result = await _orderService.AddItemsToOrderAsync(orderId, itemsDto, cancellationToken);

            var orderEntity = await _unitOfWork.Repository<Order>()
                .FirstOrDefaultAsync(
                    new Spec<Order>()
                        .Where(o => o.OrderId == orderId)
                        .Include(o => o.SellerGroups)
                        .Include(o => o.OrderItems)
                        .AsTracking(),
                    cancellationToken);

            if (orderEntity is not null)
            {
                ApplyOrderPricing(orderEntity, dto.ShippingMethodId, 0m, pricingCoupon, couponId, coupon?.EligibleBySeller, shippingBySeller);
                orderEntity.PaymentMethod = requestedMethod;

                if (requestedMethod == OrderPaymentMethod.Wallet && orderEntity.TotalAmount > 0m)
                {
                    if (_walletService is null)
                        throw new ConflictException("سرویس کیف پول در دسترس نیست.", ErrorCodes.InsufficientWalletBalance.Code);

                    var fullWalletBalance = await _walletService.GetBalanceAsync(userId.Value, cancellationToken);
                    if (fullWalletBalance < orderEntity.TotalAmount)
                        throw new ConflictException(
                            "موجودی کیف پول برای پرداخت کامل این سفارش کافی نیست.",
                            ErrorCodes.InsufficientWalletBalance.Code);
                }

                if (useWallet && _walletService is not null && orderEntity.TotalAmount > 0m)
                {
                    var walletBalance = await _walletService.GetBalanceAsync(userId.Value, cancellationToken);
                    var walletDeduction = ComputeWalletDeduction(
                        orderEntity.TotalAmount,
                        walletBalance,
                        _gatewaySettings.MinimumAmountRial,
                        enforceGatewayMinimum: requestedMethod == OrderPaymentMethod.OnlineGateway);
                    if (walletDeduction > 0m)
                    {
                        await _walletService.DebitForOrderInTransactionAsync(
                            userId.Value,
                            orderEntity.OrderId,
                            walletDeduction,
                            $"پرداخت سفارش {orderEntity.OrderNumber}",
                            cancellationToken);

                        orderEntity.ApplyWalletPayment(walletDeduction);

                        if (orderEntity.GatewayPayableAmount == 0m)
                        {
                            orderEntity.PaymentMethod = OrderPaymentMethod.Wallet;
                            var paidAt = UtcNow;
                            orderEntity.MarkPaid(paidAt);
                            orderEntity.Confirm();
                            foreach (var group in orderEntity.SellerGroups)
                            {
                                if (group.Status == SellerGroupStatus.Pending)
                                {
                                    group.ApplyCommission();
                                    _unitOfWork.Repository<OrderSellerGroup>().Update(group);
                                }
                            }

                            var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
                            if (historyRepo is not null)
                            {
                                await historyRepo.AddAsync(new OrderStatusHistory
                                {
                                    OrderId = orderEntity.OrderId,
                                    FromStatus = OrderStatus.Pending,
                                    ToStatus = OrderStatus.Processing,
                                    ChangedByUserId = userId.Value,
                                    Note = "پرداخت کامل سفارش از اعتبار کیف پول",
                                    ChangedAtUtc = paidAt
                                }, cancellationToken);
                            }

                            // Phase 17 (Batch 107): صدور رسید پرداخت‌شده، سند متوازن دفتر مالی و پیامک تأیید پرداخت.
                            var receipt = await PaymentSupport.EnsureInvoiceAsync(
                                _unitOfWork, _receiptNumberGenerator, _timeProvider, orderEntity, cancellationToken);
                            if (receipt.Status != InvoiceStatus.Paid)
                            {
                                receipt.MarkAsPaid(paidAt);
                                _unitOfWork.Repository<Invoice>().Update(receipt);
                            }

                            if (_ledgerService is not null)
                                await _ledgerService.PostWalletOrderPaidAsync(orderEntity, paidAt, cancellationToken);

                            if (_outbox is not null)
                                await _outbox.EnqueueOrderPaidAsync(orderEntity, orderEntity.TotalAmount, cancellationToken);
                        }
                    }
                }

                // Phase 17 (Batch 108): پرداخت در محل و کارت‌به‌کارت (وقتی مبلغ باقی‌مانده > 0 است).
                if (orderEntity.GatewayPayableAmount > 0m && orderEntity.PaymentMethod == OrderPaymentMethod.CashOnDelivery)
                {
                    var confirmedAt = UtcNow;
                    orderEntity.Confirm();
                    foreach (var group in orderEntity.SellerGroups)
                    {
                        if (group.Status == SellerGroupStatus.Pending)
                        {
                            group.ApplyCommission();
                            _unitOfWork.Repository<OrderSellerGroup>().Update(group);
                        }
                    }

                    var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
                    if (historyRepo is not null)
                    {
                        await historyRepo.AddAsync(new OrderStatusHistory
                        {
                            OrderId = orderEntity.OrderId,
                            FromStatus = OrderStatus.Pending,
                            ToStatus = OrderStatus.Processing,
                            ChangedByUserId = userId.Value,
                            Note = "سفارش با روش پرداخت در محل ثبت و آمادهٔ ارسال شد.",
                            ChangedAtUtc = confirmedAt
                        }, cancellationToken);
                    }

                    await PaymentSupport.EnsureInvoiceAsync(
                        _unitOfWork, _receiptNumberGenerator, _timeProvider, orderEntity, cancellationToken);
                }
                else if (orderEntity.GatewayPayableAmount > 0m && orderEntity.PaymentMethod == OrderPaymentMethod.BankTransfer)
                {
                    await PaymentSupport.EnsureInvoiceAsync(
                        _unitOfWork, _receiptNumberGenerator, _timeProvider, orderEntity, cancellationToken);
                }

                _unitOfWork.Repository<Order>().Update(orderEntity);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                result = _mapper.Map<OrderDto>(orderEntity);
            }

            if (couponEntity is not null)
            {
                couponEntity.UsedCount++;
                _unitOfWork.Repository<Coupon>().Update(couponEntity);
            }

            foreach (var item in cart.Items.ToList())
            {
                _unitOfWork.Repository<CartItem>().Delete(item);
                cart.Items.Remove(item);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (DbUpdateException) when (idempotencyKey is not null)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            var existingOrder = await FindExistingIdempotentOrderAsync(customer.CustomerId, idempotencyKey, cancellationToken);
            if (existingOrder is not null)
                return _mapper.Map<OrderDto>(existingOrder);

            throw;
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw new ConflictException(
                "سقف استفاده از کد تخفیف یا موجودی کالا به‌طور هم‌زمان توسط کاربر دیگری تغییر کرد.",
                "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        _logger.LogInformation("Cart {CartId} checked out into order {OrderId}", cart.CartId, orderId);
        return result;
    }

    private async Task<Order?> FindExistingIdempotentOrderAsync(
        int customerId,
        string idempotencyKey,
        CancellationToken cancellationToken)
        => await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(
                new Spec<Order>().Where(o => o.CustomerId == customerId && o.IdempotencyKey == idempotencyKey),
                cancellationToken);

    private async Task<Customer> GetOrProvisionCustomerAsync(int userId, CancellationToken cancellationToken)
    {
        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId), cancellationToken);

        if (customer is not null)
            return customer;

        customer = new Customer { UserId = userId };
        await _unitOfWork.Repository<Customer>().AddAsync(customer, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return customer;
    }

    private void ApplyOrderPricing(
        Order orderEntity,
        int? shippingMethodId,
        decimal shippingFeePerParcel,
        PricingCoupon? pricingCoupon,
        int? couponId,
        IReadOnlyDictionary<int, decimal>? eligibleBySeller = null,
        IReadOnlyDictionary<int, decimal>? shippingBySeller = null)
    {
        var groupsBySeller = orderEntity.SellerGroups.ToDictionary(g => g.SellerId);
        var pricing = _pricingService.Calculate(new PricingRequest(
            groupsBySeller.Values.Select(g =>
            {
                decimal? eligibleSubTotal = eligibleBySeller is not null
                    ? eligibleBySeller.GetValueOrDefault(g.SellerId, 0m)
                    : null;
                decimal? shippingOverride = shippingBySeller is not null
                    ? shippingBySeller.GetValueOrDefault(g.SellerId, shippingFeePerParcel)
                    : null;
                return new PricingGroupInput(g.SellerId, g.SubTotal, g.CommissionRate, eligibleSubTotal, shippingOverride);
            }).ToList(),
            shippingFeePerParcel,
            pricingCoupon,
            _gatewaySettings.MinimumAmountRial));

        if (pricing.DiscountCappedByMinimumPayable)
        {
            _logger.LogInformation(
                "Coupon {CouponId} discount on order {OrderId} capped to {Discount} IRR to keep the payable at the gateway minimum",
                couponId,
                orderEntity.OrderId,
                pricing.DiscountAmount);
        }

        orderEntity.ApplyDiscountsAndShipping(pricing.DiscountAmount, pricing.ShippingTotal, couponId, shippingMethodId);
        if (orderEntity.TotalAmount != pricing.PayableTotal)
            throw new InvalidOperationException(
                $"Order {orderEntity.OrderId} total {orderEntity.TotalAmount} differs from the priced total {pricing.PayableTotal}.");

        foreach (var priced in pricing.Groups)
        {
            var group = groupsBySeller[priced.SellerId];
            group.ApplyPricing(priced.DiscountAmount, priced.PlatformDiscountShare, priced.ShippingAmount);
            if (group.CommissionAmount != priced.CommissionAmount || group.SellerPayable != priced.SellerPayable)
                throw new InvalidOperationException(
                    $"Seller group {priced.SellerId} of order {orderEntity.OrderId} does not match the priced settlement.");
            _unitOfWork.Repository<OrderSellerGroup>().Update(group);
        }
    }

    private async Task<(string FullName, string Address, string? Province, string? City, string? PostalCode, int? ProvinceId)>
        ResolveShippingInfoAsync(int userId, CheckoutDto dto, CancellationToken cancellationToken)
    {
        if (dto.AddressId.HasValue)
        {
            if (string.IsNullOrWhiteSpace(dto.ShippingPhoneNumber))
                throw new BusinessException("اطلاعات ارسال سفارش کامل نیست.", "CHECKOUT_SHIPPING_REQUIRED");

            return await ResolveAddressSnapshotAsync(userId, dto.AddressId.Value, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(dto.ShippingFullName)
            || string.IsNullOrWhiteSpace(dto.ShippingAddress)
            || string.IsNullOrWhiteSpace(dto.ShippingPhoneNumber))
            throw new BusinessException("اطلاعات ارسال سفارش کامل نیست.", "CHECKOUT_SHIPPING_REQUIRED");

        return (dto.ShippingFullName, dto.ShippingAddress, dto.ShippingProvince, dto.ShippingCity, dto.ShippingPostalCode, dto.ProvinceId);
    }

    private async Task<Dictionary<int, SellerProduct>> LoadAndValidateItemsAsync(
        Cart cart,
        CancellationToken cancellationToken)
    {
        var listings = await CartSupport.LoadListingsAsync(_unitOfWork, cart.Items.Select(i => i.ListingId), cancellationToken);

        foreach (var item in cart.Items.OrderBy(i => i.CartItemId))
        {
            if (!listings.TryGetValue(item.ListingId, out var listing))
                throw new NotFoundException(
                    $"پیشنهاد فروش {item.ListingId} دیگر موجود نیست.",
                    "LISTING_NOT_FOUND");

            await CartSupport.EnsureListingPurchasableAsync(
                _unitOfWork,
                listing,
                $"«{listing.Variant?.Name ?? listing.VariantId.ToString()}» دیگر قابل خرید نیست.",
                cancellationToken);

            await ListingQuantityRule.EnsureValidAsync(_unitOfWork, item.ListingId, item.Quantity, cancellationToken);
            await CartSupport.EnsureStockAsync(_unitOfWork, _inventoryService, item.ListingId, item.Quantity, cancellationToken);
        }

        return listings;
    }

    private static Dictionary<int, int> CalculateWeightsBySellerGrams(Cart cart, IReadOnlyDictionary<int, SellerProduct> listings)
    {
        var rawBySeller = new Dictionary<int, decimal>();
        foreach (var item in cart.Items)
        {
            if (!listings.TryGetValue(item.ListingId, out var listing))
                continue;

            var sellerId = listing.SellerId;
            rawBySeller.TryAdd(sellerId, 0m);
            if (listing.Variant?.WeightGrams is > 0)
                rawBySeller[sellerId] += item.Quantity * listing.Variant.WeightGrams.Value;
        }

        return rawBySeller.ToDictionary(
            kv => kv.Key,
            kv => kv.Value <= 0m ? 0 : (int)Math.Ceiling(kv.Value));
    }

    private async Task<Dictionary<int, decimal>> ResolveShippingFeesBySellerAsync(
        int? shippingMethodId,
        int? provinceId,
        IReadOnlyDictionary<int, int> weightsBySellerGrams,
        decimal cartItemsTotal,
        CancellationToken cancellationToken)
    {
        if (shippingMethodId.HasValue)
        {
            var shippingMethod = await _unitOfWork.Repository<ShippingMethod>()
                .GetByIdAsync(shippingMethodId.Value, cancellationToken);
            if (shippingMethod is null || !shippingMethod.IsActive)
                throw new UnprocessableEntityException("روش ارسال نامعتبر یا غیرفعال است.", "INVALID_SHIPPING_METHOD");

            var baseCost = shippingMethod.BaseCost;
            var costPerKg = shippingMethod.CostPerKg;

            if (provinceId.HasValue)
            {
                var zone = await _unitOfWork.Repository<ShippingMethodZone>()
                    .FirstOrDefaultAsync(
                        new Spec<ShippingMethodZone>()
                            .Where(z => z.ShippingMethodId == shippingMethodId.Value && z.ProvinceId == provinceId.Value),
                        cancellationToken);

                if (zone is not null)
                {
                    if (!zone.IsAvailable)
                        throw new UnprocessableEntityException(
                            "این روش ارسال برای استان انتخاب‌شده در دسترس نیست.",
                            "SHIPPING_METHOD_NOT_AVAILABLE_IN_PROVINCE");

                    baseCost = zone.BaseCost;
                    costPerKg = zone.CostPerKg;
                }
            }

            var freeShipping = false;
            if (_storeSettingsService is not null)
            {
                var settings = await _storeSettingsService.GetSettingsAsync(cancellationToken);
                freeShipping = settings.FreeShippingThresholdRial is > 0m
                               && cartItemsTotal >= settings.FreeShippingThresholdRial.Value;
            }

            var roundedBase = RialMoney.Round(baseCost);
            var fees = new Dictionary<int, decimal>(weightsBySellerGrams.Count);
            foreach (var (sellerId, weightGrams) in weightsBySellerGrams)
            {
                if (freeShipping)
                {
                    fees[sellerId] = 0m;
                    continue;
                }

                var weightSurcharge = 0m;
                if (costPerKg > 0m && weightGrams > 0)
                {
                    var billableKg = Math.Ceiling(weightGrams / 1000m);
                    weightSurcharge = RialMoney.Round(billableKg * costPerKg);
                }

                fees[sellerId] = roundedBase + weightSurcharge;
            }

            return fees;
        }

        if (await _unitOfWork.Repository<ShippingMethod>().AnyAsync(m => m.IsActive, cancellationToken))
            throw new UnprocessableEntityException("انتخاب روش ارسال برای ثبت سفارش الزامی است.", "SHIPPING_METHOD_REQUIRED");

        return weightsBySellerGrams.Keys.ToDictionary(id => id, _ => 0m);
    }

    private sealed record ResolvedCoupon(Coupon Entity, PricingCoupon Pricing, IReadOnlyDictionary<int, decimal>? EligibleBySeller = null);

    private async Task<ResolvedCoupon?> ResolveCouponAsync(
        string? couponCode,
        int? customerId,
        Cart cart,
        IReadOnlyDictionary<int, SellerProduct> listings,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(couponCode))
            return null;

        var normalizedCode = couponCode.Trim().ToUpperInvariant();
        var couponEntity = await _unitOfWork.Repository<Coupon>()
            .FirstOrDefaultAsync(
                new Spec<Coupon>().Where(c => c.Code == normalizedCode && c.IsActive).AsTracking(),
                cancellationToken);

        if (couponEntity is null)
            throw new UnprocessableEntityException("کد تخفیف معتبر نیست.", "INVALID_COUPON");

        var now = UtcNow;

        if (couponEntity.StartsAtUtc.HasValue && couponEntity.StartsAtUtc.Value > now)
            throw new UnprocessableEntityException("این کد تخفیف هنوز فعال نشده است.", "COUPON_NOT_STARTED");

        if (couponEntity.ExpiresAtUtc.HasValue && couponEntity.ExpiresAtUtc.Value < now)
            throw new UnprocessableEntityException("کد تخفیف منقضی شده است.", "COUPON_EXPIRED");

        if (couponEntity.UsageLimit.HasValue && couponEntity.UsedCount >= couponEntity.UsageLimit.Value)
            throw new UnprocessableEntityException("ظرفیت استفاده از این کد تخفیف به پایان رسیده است.", "COUPON_LIMIT_REACHED");

        if (couponEntity.FirstOrderOnly)
        {
            if (!customerId.HasValue)
                throw new UnprocessableEntityException(
                    "برای استفاده از کد تخفیف اولین سفارش باید وارد حساب کاربری شوید.",
                    "COUPON_FIRST_ORDER_ONLY");

            var hasPriorOrder = await _unitOfWork.Repository<Order>()
                .AnyAsync(o => o.CustomerId == customerId.Value && o.Status != OrderStatus.Cancelled, cancellationToken);

            if (hasPriorOrder)
                throw new UnprocessableEntityException(
                    "این کد تخفیف فقط برای اولین سفارش قابل استفاده است.",
                    "COUPON_FIRST_ORDER_ONLY");
        }

        if (customerId.HasValue && couponEntity.UsageLimitPerUser.HasValue)
        {
            var userUsageCount = await _unitOfWork.Repository<Order>()
                .CountAsync(
                    new Spec<Order>().Where(o => o.CustomerId == customerId.Value && o.CouponId == couponEntity.CouponId && o.Status != OrderStatus.Cancelled),
                    cancellationToken);

            if (userUsageCount >= couponEntity.UsageLimitPerUser.Value)
                throw new UnprocessableEntityException("شما به سقف مجاز استفاده از این کد تخفیف رسیده‌اید.", "COUPON_LIMIT_REACHED");
        }

        var itemsTotal = cart.Items.Sum(i =>
        {
            listings.TryGetValue(i.ListingId, out var l);
            return RialMoney.LineTotal(i.Quantity, l?.ResolveUnitPrice(i.Quantity) ?? i.UnitPrice);
        });

        decimal? eligibleItemsTotal = null;
        IReadOnlyDictionary<int, decimal>? eligibleBySeller = null;
        if (couponEntity.CategoryId.HasValue || couponEntity.BrandId.HasValue || couponEntity.ProductId.HasValue)
        {
            (eligibleItemsTotal, eligibleBySeller) = await CalculateTargetedEligibleBySellerAsync(couponEntity, cart, listings, cancellationToken);
            if (eligibleItemsTotal.Value <= 0m)
                throw new UnprocessableEntityException(
                    "این کد تخفیف شامل کالاهای موجود در سبد خرید شما نمی‌شود.",
                    "COUPON_NOT_APPLICABLE");
        }

        var thresholdBase = eligibleItemsTotal ?? itemsTotal;
        if (couponEntity.MinOrderAmount.HasValue && thresholdBase < couponEntity.MinOrderAmount.Value)
            throw new UnprocessableEntityException(
                $"حداقل مبلغ سفارش برای اعمال این کد تخفیف {couponEntity.MinOrderAmount.Value:N0} است.",
                "COUPON_MIN_AMOUNT_NOT_MET");

        return new ResolvedCoupon(
            couponEntity,
            new PricingCoupon(
                couponEntity.DiscountPercentage,
                couponEntity.MaxDiscountAmount,
                couponEntity.FundedBy,
                couponEntity.DiscountType,
                couponEntity.FixedAmount,
                eligibleItemsTotal),
            eligibleBySeller);
    }

    private async Task<(decimal Total, Dictionary<int, decimal> BySeller)> CalculateTargetedEligibleBySellerAsync(
        Coupon coupon,
        Cart cart,
        IReadOnlyDictionary<int, SellerProduct> listings,
        CancellationToken cancellationToken)
    {
        var productIds = listings.Values
            .Select(l => l.Variant?.ProductId ?? 0)
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        var bySeller = new Dictionary<int, decimal>();
        if (productIds.Count == 0)
            return (0m, bySeller);

        var products = (await _unitOfWork.Repository<Product>()
            .ListAsync(
                new Spec<Product>()
                    .Where(p => productIds.Contains(p.ProductId))
                    .Include(p => p.Subcategory),
                cancellationToken))
            .ToDictionary(p => p.ProductId);

        HashSet<int>? eligibleCategoryIds = null;
        if (coupon.CategoryId.HasValue)
            eligibleCategoryIds = await ResolveCategoryWithDescendantsAsync(coupon.CategoryId.Value, cancellationToken);

        decimal eligibleTotal = 0m;
        foreach (var item in cart.Items)
        {
            if (!listings.TryGetValue(item.ListingId, out var listing))
                continue;

            var productId = listing.Variant?.ProductId ?? 0;
            if (!products.TryGetValue(productId, out var product))
                continue;

            if (coupon.ProductId.HasValue && product.ProductId != coupon.ProductId.Value)
                continue;

            if (coupon.BrandId.HasValue && product.BrandId != coupon.BrandId.Value)
                continue;

            if (eligibleCategoryIds is not null)
            {
                var catId = product.CategoryId ?? product.Subcategory?.CategoryId;
                if (!catId.HasValue || !eligibleCategoryIds.Contains(catId.Value))
                    continue;
            }

            var lineTotal = RialMoney.LineTotal(item.Quantity, listing.ResolveUnitPrice(item.Quantity));
            eligibleTotal += lineTotal;
            bySeller[listing.SellerId] = bySeller.GetValueOrDefault(listing.SellerId, 0m) + lineTotal;
        }

        return (eligibleTotal, bySeller);
    }

    private async Task<HashSet<int>> ResolveCategoryWithDescendantsAsync(int rootCategoryId, CancellationToken cancellationToken)
    {
        var allCategories = await _unitOfWork.Repository<ProductCategory>()
            .Query()
            .AsNoTracking()
            .Select(c => new { c.CategoryId, c.ParentCategoryId })
            .ToListAsync(cancellationToken);

        var childrenByParent = allCategories
            .Where(c => c.ParentCategoryId.HasValue)
            .GroupBy(c => c.ParentCategoryId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.CategoryId).ToList());

        var result = new HashSet<int> { rootCategoryId };
        var queue = new Queue<int>();
        queue.Enqueue(rootCategoryId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var children))
                continue;

            foreach (var child in children)
            {
                if (result.Add(child))
                    queue.Enqueue(child);
            }
        }

        return result;
    }

    private async Task<(string FullName, string Address, string? Province, string? City, string? PostalCode, int? ProvinceId)>
        ResolveAddressSnapshotAsync(int userId, int addressId, CancellationToken cancellationToken)
    {
        var address = await _unitOfWork.Repository<Address>()
            .FirstOrDefaultAsync(new Spec<Address>().Where(a => a.AddressId == addressId), cancellationToken);

        if (address is null)
            throw new NotFoundException("آدرس یافت نشد.", "ADDRESS_NOT_FOUND");

        if (address.UserId != userId)
            throw new ForbiddenException("این آدرس متعلق به کاربر دیگری است.", "ADDRESS_FORBIDDEN");

        var city = await _unitOfWork.Repository<City>().GetByIdAsync(address.CityId, cancellationToken);
        var province = city is null
            ? null
            : await _unitOfWork.Repository<Province>().GetByIdAsync(city.ProvinceId, cancellationToken);

        var fullName = $"{address.RecipientFirstName} {address.RecipientLastName}".Trim();
        return (fullName, BuildAddressText(address), province?.ProvinceName, city?.CityName, address.PostalCode, city?.ProvinceId);
    }

    private static string BuildAddressText(Address address)
    {
        var parts = new List<string> { address.StreetAddress.Trim() };

        if (!string.IsNullOrWhiteSpace(address.Plaque))
            parts.Add($"پلاک {address.Plaque.Trim()}");
        if (!string.IsNullOrWhiteSpace(address.Unit))
            parts.Add($"واحد {address.Unit.Trim()}");
        if (!string.IsNullOrWhiteSpace(address.ExtraDescription))
            parts.Add(address.ExtraDescription.Trim());

        var text = string.Join("، ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return text.Length <= 500 ? text : text[..500];
    }

    private static decimal ComputeWalletDeduction(
        decimal payableTotal,
        decimal walletBalance,
        decimal gatewayMinimumRial,
        bool enforceGatewayMinimum = true)
    {
        if (payableTotal <= 0m || walletBalance <= 0m)
            return 0m;

        var wholeBalance = decimal.Floor(walletBalance);
        if (wholeBalance >= payableTotal)
            return payableTotal;

        if (!enforceGatewayMinimum)
            return wholeBalance;

        // در پرداخت ترکیبی آنلاین، باقی‌ماندهٔ درگاه نباید از حداقل مجاز درگاه کمتر شود.
        var minGateway = Math.Max(0m, decimal.Ceiling(gatewayMinimumRial));
        var maxPartial = Math.Max(0m, payableTotal - minGateway);
        return Math.Min(wholeBalance, maxPartial);
    }

    private static string? NormalizeIdempotencyKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;

        var trimmed = key.Trim();
        if (trimmed.Length > 100)
            throw new UnprocessableEntityException("کلید یکتایی نباید بیش از ۱۰۰ کاراکتر باشد.", "VALIDATION_ERROR");

        return trimmed;
    }
}