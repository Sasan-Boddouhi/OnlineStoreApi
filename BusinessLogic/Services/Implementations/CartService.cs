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

namespace BusinessLogic.Services.Implementations
{
    /// <summary>
    /// Phase 4 — سبد خرید و نهایی‌سازی سفارش.
    /// </summary>
    public sealed class CartService : ICartService
    {
        /// <summary>سقف تعداد هر قلم در سبد؛ جلوی ورودی‌های مخرب/اشتباه را می‌گیرد.</summary>
        private const decimal MaxLineQuantity = 1000m;

        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<CartService> _logger;
        private readonly IInventoryService _inventoryService;
        private readonly IOrderService _orderService;
        private readonly IMapper _mapper;
        private readonly IPricingService _pricingService;
        private readonly PaymentGatewaySettings _gatewaySettings;
        private readonly CommissionSettings _commissionSettings;
        private readonly TimeProvider _timeProvider;

        private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

        public CartService(
            IUnitOfWork unitOfWork,
            ILogger<CartService> logger,
            IInventoryService inventoryService,
            IOrderService orderService,
            IMapper mapper,
            IPricingService pricingService,
            IOptions<PaymentGatewaySettings> gatewaySettings,
            IOptions<CommissionSettings> commissionSettings,
            TimeProvider? timeProvider = null)
        {
            _unitOfWork = unitOfWork;
            _logger = logger;
            _inventoryService = inventoryService;
            _orderService = orderService;
            _mapper = mapper;
            _pricingService = pricingService;
            _gatewaySettings = gatewaySettings.Value;
            _commissionSettings = commissionSettings.Value;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public CartService(
            IUnitOfWork unitOfWork,
            ILogger<CartService> logger,
            IInventoryService inventoryService,
            IOrderService orderService,
            TimeProvider? timeProvider = null)
            : this(unitOfWork, logger, inventoryService, orderService, null!,
                new PricingService(), Options.Create(new PaymentGatewaySettings()),
                Options.Create(new CommissionSettings()), timeProvider)
        {
        }

        // ==================== ابزارهای داخلی ====================

        private static void EnsureOwner(int? userId, string? sessionId)
        {
            if (!userId.HasValue && string.IsNullOrWhiteSpace(sessionId))
                throw new BusinessException(
                    "برای استفاده از سبد خرید یا وارد شوید یا شناسهٔ نشست را بفرستید.",
                    "CART_OWNER_REQUIRED");
        }

        private async Task<Cart?> FindCartAsync(
            int? userId,
            string? sessionId,
            bool tracking,
            CancellationToken cancellationToken)
        {
            var spec = new Spec<Cart>().Include(c => c.Items);

            if (userId.HasValue)
                spec.Where(c => c.UserId == userId.Value);
            else
                spec.Where(c => c.SessionId == sessionId);

            if (tracking)
                spec.AsTracking();

            return await _unitOfWork.Repository<Cart>().FirstOrDefaultAsync(spec, cancellationToken);
        }

        private async Task<Cart> GetOrCreateCartAsync(
            int? userId,
            string? sessionId,
            CancellationToken cancellationToken)
        {
            EnsureOwner(userId, sessionId);

            var existing = await FindCartAsync(userId, sessionId, tracking: true, cancellationToken);
            if (existing is not null)
                return existing;

            var cart = new Cart
            {
                UserId = userId,
                SessionId = userId.HasValue ? null : sessionId
            };

            await _unitOfWork.Repository<Cart>().AddAsync(cart, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Cart {CartId} created for {Owner}", cart.CartId, userId.HasValue ? $"user {userId}" : $"session {sessionId}");
            return cart;
        }

        /// <summary>
        /// Listingها جداگانه بارگذاری می‌شوند تا به ThenInclude نیاز نباشد
        /// (Spec فعلی فقط Include تک‌سطحی دارد) و دو کوئری ساده و قابل پیش‌بینی بمانیم.
        /// </summary>
        private async Task<Dictionary<int, SellerProduct>> LoadListingsAsync(
            IEnumerable<int> listingIds,
            CancellationToken cancellationToken)
        {
            var ids = listingIds.Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<int, SellerProduct>();

            // Phase 6: Listing به Variant وصل است، نه به Product.
            // Spec فقط include یک‌سطحی دارد، پس محصول از طریق واریانت در کوئری دوم خوانده می‌شود.
            var spec = new Spec<SellerProduct>()
                .Where(l => ids.Contains(l.ListingId))
                .Include(l => l.Variant)
                .Include(l => l.Seller);

            var listings = await _unitOfWork.Repository<SellerProduct>()
                .ListAsync(spec, cancellationToken);

            return listings.ToDictionary(l => l.ListingId);
        }

        /// <summary>
        /// نام محصول از واریانتِ هر Listing استخراج و در یک کوئری جدا خوانده می‌شود.
        /// </summary>
        private async Task<Dictionary<int, (string Name, string? ImageUrl)>> LoadProductInfoAsync(
            Dictionary<int, SellerProduct> listings,
            CancellationToken cancellationToken)
        {
            var productIds = listings.Values
                .Select(l => l.Variant?.ProductId ?? 0)
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (productIds.Count == 0)
                return new Dictionary<int, (string Name, string? ImageUrl)>();

            var spec = new Spec<Product>()
                .Where(p => productIds.Contains(p.ProductId))
                .Include(p => p.Images);
            var products = await _unitOfWork.Repository<Product>().ListAsync(spec, cancellationToken);

            return products.ToDictionary(
                p => p.ProductId,
                p => (p.Name, (string?)p.Images
                    .OrderByDescending(i => i.IsPrimary)
                    .ThenBy(i => i.SortOrder)
                    .ThenBy(i => i.ProductImageId)
                    .Select(i => i.Url)
                    .FirstOrDefault()));
        }

        private async Task<SellerProduct> LoadActiveListingAsync(int listingId, CancellationToken cancellationToken)
        {
            var listing = await _unitOfWork.Repository<SellerProduct>()
                .FirstOrDefaultAsync(
                    new Spec<SellerProduct>()
                        .Where(l => l.ListingId == listingId)
                        .Include(l => l.Seller),
                    cancellationToken);

            if (listing is null)
                throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

            await EnsureListingPurchasableAsync(listing, "این پیشنهاد فروش در حال حاضر فعال نیست.", cancellationToken);

            return listing;
        }

        /// <summary>
        /// Batch 6 (F-15): پیشنهاد فروش فقط وقتی قابل خرید است که خودش Active، فروشنده‌اش
        /// تأییدشده و فعال، و واریانت و محصولش هم فعال باشند. محصول حذف‌شده (IsActive = false)
        /// پیش‌تر از همین مسیر قابل خرید می‌ماند.
        /// تعارض وضعیت است، نه ورودی نامعتبر ⇒ 409.
        /// </summary>
        private async Task EnsureListingPurchasableAsync(
            SellerProduct listing,
            string message,
            CancellationToken cancellationToken)
        {
            var purchasable =
                listing.Status == SellerProductStatus.Active &&
                listing.Seller != null &&
                listing.Seller.Status == SellerStatus.Approved &&
                listing.Seller.IsActive &&
                await _unitOfWork.Repository<ProductVariant>().AnyAsync(
                    v => v.VariantId == listing.VariantId && v.IsActive && v.Product.IsActive,
                    cancellationToken);

            if (!purchasable)
                throw new ConflictException(message, "LISTING_NOT_AVAILABLE");
        }

        private async Task EnsureStockAsync(int listingId, decimal quantity, CancellationToken cancellationToken)
        {
            var listing = await _unitOfWork.Repository<SellerProduct>()
                .FirstOrDefaultAsync(
                    new Spec<SellerProduct>()
                        .Where(l => l.ListingId == listingId)
                        .Include(l => l.Seller),
                    cancellationToken);

            if (listing is null)
                throw new ConflictException("این پیشنهاد فروش در حال حاضر فعال نیست.", "LISTING_NOT_AVAILABLE");

            await EnsureListingPurchasableAsync(listing, "این پیشنهاد فروش در حال حاضر فعال نیست.", cancellationToken);

            var available = await _inventoryService.GetAvailableAsync(listingId, cancellationToken);
            if (available < quantity)
                // Batch 7b: کمبود موجودی تعارض وضعیت است (409)، هم‌سو با Inventory.Reserve در دامنه.
                throw new ConflictException("موجودی کافی نیست.", "INSUFFICIENT_STOCK");
        }

        /// <summary>
        /// Batch 63 — اعتبارسنجی مشترک اقلام سبد برای quote و checkout: Listing موجود و قابل خرید،
        /// مقدار مجاز واحد کالا و موجودی کافی. دیکشنری Listingها برگردانده می‌شود تا فراخوان دوباره نخواند.
        /// </summary>
        private async Task<Dictionary<int, SellerProduct>> LoadAndValidateItemsAsync(
            Cart cart,
            CancellationToken cancellationToken)
        {
            var listings = await LoadListingsAsync(cart.Items.Select(i => i.ListingId), cancellationToken);

            foreach (var item in cart.Items.OrderBy(i => i.CartItemId))
            {
                if (!listings.TryGetValue(item.ListingId, out var listing))
                    throw new NotFoundException(
                        $"پیشنهاد فروش {item.ListingId} دیگر موجود نیست.", "LISTING_NOT_FOUND");

                await EnsureListingPurchasableAsync(
                    listing,
                    $"«{listing.Variant?.Name ?? listing.VariantId.ToString()}» دیگر قابل خرید نیست.",
                    cancellationToken);

                // Batch 45c: قلمی که پیش از 45c با مقدار نامعتبر در سبد مانده، به سفارش نمی‌رسد.
                await ListingQuantityRule.EnsureValidAsync(_unitOfWork, item.ListingId, item.Quantity, cancellationToken);
                await EnsureStockAsync(item.ListingId, item.Quantity, cancellationToken);
            }

            return listings;
        }

        /// <summary>
        /// Batch 63 — هزینهٔ هر بسته از روش ارسال فعال خوانده می‌شود (همان قاعدهٔ Batch 6/F-11 و Batch 45/N4).
        /// اگر هیچ روش فعالی وجود ندارد، ارسال رایگان است؛ وگرنه انتخاب روش الزامی است.
        /// </summary>
        private async Task<decimal> ResolveShippingFeePerParcelAsync(
            int? shippingMethodId,
            CancellationToken cancellationToken)
        {
            if (shippingMethodId.HasValue)
            {
                var shippingMethod = await _unitOfWork.Repository<ShippingMethod>()
                    .GetByIdAsync(shippingMethodId.Value, cancellationToken);
                if (shippingMethod is null || !shippingMethod.IsActive)
                    throw new UnprocessableEntityException("روش ارسال نامعتبر یا غیرفعال است.", "INVALID_SHIPPING_METHOD");

                return shippingMethod.BaseCost;
            }

            if (await _unitOfWork.Repository<ShippingMethod>().AnyAsync(m => m.IsActive, cancellationToken))
                throw new UnprocessableEntityException("انتخاب روش ارسال برای ثبت سفارش الزامی است.", "SHIPPING_METHOD_REQUIRED");

            return 0;
        }

        /// <summary>Batch 63 — کوپن اعتبارسنجی‌شده و ورودی قیمت‌گذاری آن.</summary>
        private sealed record ResolvedCoupon(Coupon Entity, PricingCoupon Pricing);

        /// <summary>
        /// Batch 63 — اعتبارسنجی کوپن در یک نقطه، مشترک بین quote و checkout (انقضا، سقف کلی، سقف هر کاربر
        /// و حداقل مبلغ سفارش). برای مهمان <paramref name="customerId"/> خالی است و سقف هر کاربر در checkout
        /// (که مشتری الزامی است) سنجیده می‌شود؛ quote فقط پیش‌نمایش است.
        /// </summary>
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
                .FirstOrDefaultAsync(new Spec<Coupon>().Where(c => c.Code == normalizedCode && c.IsActive).AsTracking(), cancellationToken);

            if (couponEntity is null)
                throw new UnprocessableEntityException("کد تخفیف معتبر نیست.", "INVALID_COUPON");

            var now = UtcNow;

            // Batch 72: کوپن زمان‌دار پیش از آغاز اعتبار پذیرفته نمی‌شود.
            if (couponEntity.StartsAtUtc.HasValue && couponEntity.StartsAtUtc.Value > now)
                throw new UnprocessableEntityException("این کد تخفیف هنوز فعال نشده است.", "COUPON_NOT_STARTED");

            if (couponEntity.ExpiresAtUtc.HasValue && couponEntity.ExpiresAtUtc.Value < now)
                throw new UnprocessableEntityException("کد تخفیف منقضی شده است.", "COUPON_EXPIRED");

            // بررسی سقف استفاده کلی کوپن (M7.12)
            if (couponEntity.UsageLimit.HasValue && couponEntity.UsedCount >= couponEntity.UsageLimit.Value)
                throw new UnprocessableEntityException("ظرفیت استفاده از این کد تخفیف به پایان رسیده است.", "COUPON_LIMIT_REACHED");

            // بررسی سقف استفاده به ازای هر کاربر — به استثنای سفارش‌های لغوشده (M7.13)
            if (customerId.HasValue && couponEntity.UsageLimitPerUser.HasValue)
            {
                var userUsageCount = await _unitOfWork.Repository<Order>()
                    .CountAsync(new Spec<Order>().Where(o => o.CustomerId == customerId.Value && o.CouponId == couponEntity.CouponId && o.Status != OrderStatus.Cancelled), cancellationToken);

                if (userUsageCount >= couponEntity.UsageLimitPerUser.Value)
                    throw new UnprocessableEntityException("شما به سقف مجاز استفاده از این کد تخفیف رسیده‌اید.", "COUPON_LIMIT_REACHED");
            }

            var itemsTotal = cart.Items.Sum(i =>
            {
                listings.TryGetValue(i.ListingId, out var l);
                return RialMoney.LineTotal(i.Quantity, l?.Price ?? i.UnitPrice);
            });

            if (couponEntity.MinOrderAmount.HasValue && itemsTotal < couponEntity.MinOrderAmount.Value)
                throw new UnprocessableEntityException($"حداقل مبلغ سفارش برای اعمال این کد تخفیف {couponEntity.MinOrderAmount.Value:N0} است.", "COUPON_MIN_AMOUNT_NOT_MET");

            // Batch 45 (FIN-06/FIN-09): مبلغ تخفیف فقط در PricingService حساب می‌شود (ریال کامل، سقف N7).
            return new ResolvedCoupon(
                couponEntity,
                new PricingCoupon(
                    couponEntity.DiscountPercentage,
                    couponEntity.MaxDiscountAmount,
                    couponEntity.FundedBy,
                    couponEntity.DiscountType,
                    couponEntity.FixedAmount));
        }

        /// <summary>
        /// Batch 63 — snapshot آدرس ذخیره‌شده برای checkout. مالکیت آدرس سنجیده می‌شود (IDOR) و نام، متن آدرس،
        /// استان، شهر و کد پستی از همان ردیف خوانده می‌شوند تا تغییر بعدی آدرس، سفارش ثبت‌شده را عوض نکند.
        /// </summary>
        private async Task<(string FullName, string Address, string? Province, string? City, string? PostalCode)>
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

            return (fullName, BuildAddressText(address), province?.ProvinceName, city?.CityName, address.PostalCode);
        }

        /// <summary>متن خوانای آدرس از بخش‌های ساختاریافته؛ حداکثر ۵۰۰ نویسه (ستون Order.ShippingAddress).</summary>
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

        /// <summary>
        /// Batch 63 — کلید idempotency از هدر یا بدنه می‌آید و ممکن است از اعتبارسنج بدنه عبور نکرده باشد؛
        /// طول ستون Order.IdempotencyKey سقف دارد، پس همان‌جا هم سنجیده می‌شود.
        /// </summary>
        private static string? NormalizeIdempotencyKey(string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return null;

            var trimmed = key.Trim();
            if (trimmed.Length > 100)
                throw new UnprocessableEntityException("کلید یکتایی نباید بیش از ۱۰۰ کاراکتر باشد.", "VALIDATION_ERROR");

            return trimmed;
        }

        /// <summary>
        /// قیمت نمایشی سبد از Listing فعلی خوانده می‌شود، نه از snapshot قدیمی؛
        /// وگرنه کاربر قیمتی در سبد می‌دید و در سفارش قیمت دیگری پرداخت می‌کرد.
        /// UnitPrice در CartItem فقط سابقهٔ قیمت هنگام افزودن است.
        /// </summary>
        private async Task<CartDto> MapCartAsync(Cart cart, CancellationToken cancellationToken)
        {
            var listings = await LoadListingsAsync(cart.Items.Select(i => i.ListingId), cancellationToken);
            var productInfo = await LoadProductInfoAsync(listings, cancellationToken);

            var items = cart.Items
                .OrderBy(i => i.CartItemId)
                .Select(i =>
                {
                    listings.TryGetValue(i.ListingId, out var listing);
                    var unitPrice = listing?.Price ?? i.UnitPrice;
                    var prodId = listing?.Variant?.ProductId ?? 0;
                    productInfo.TryGetValue(prodId, out var pInfo);

                    return new CartItemDto
                    {
                        CartItemId = i.CartItemId,
                        ListingId = i.ListingId,
                        SellerId = listing?.SellerId ?? 0,
                        SellerStoreName = listing?.Seller?.StoreName ?? string.Empty,
                        ProductName = pInfo.Name ?? string.Empty,
                        ProductImageUrl = pInfo.ImageUrl,
                        // Phase 7: اگر نام واریانت خالی بود، SKU و در نهایت خالی.
                        VariantName = listing?.Variant?.Name ?? listing?.Variant?.Sku,
                        UnitPrice = unitPrice,
                        Quantity = i.Quantity,
                        // Batch 45b: همان گرد کردن قلم سفارش، تا جمع سبد با مبلغ سفارش یکی باشد.
                        LineTotal = RialMoney.LineTotal(i.Quantity, unitPrice)
                    };
                })
                .ToList();

            if (_mapper != null)
            {
                var cartDto = _mapper.Map<CartDto>(cart);
                cartDto.Items = items;
                cartDto.TotalItems = items.Count;
                cartDto.TotalAmount = items.Sum(i => i.LineTotal);
                return cartDto;
            }

            return new CartDto
            {
                CartId = cart.CartId,
                IsAnonymous = cart.IsAnonymous,
                Items = items,
                TotalItems = items.Count,
                TotalAmount = items.Sum(i => i.LineTotal)
            };
        }

        // ==================== عملیات سبد ====================

        public async Task<CartDto> GetCartAsync(
            int? userId,
            string? sessionId,
            CancellationToken cancellationToken = default)
        {
            var cart = await GetOrCreateCartAsync(userId, sessionId, cancellationToken);
            return await MapCartAsync(cart, cancellationToken);
        }

        public async Task<CartDto> AddItemAsync(
            int? userId,
            string? sessionId,
            AddCartItemDto dto,
            CancellationToken cancellationToken = default)
        {
            if (dto.Quantity <= 0)
                throw new BusinessException("تعداد باید بزرگ‌تر از صفر باشد.", "INVALID_QUANTITY");

            var listing = await LoadActiveListingAsync(dto.ListingId, cancellationToken);

            // Batch 45c: مقدار تابع واحد کالاست (نیم گوشی ممکن نیست؛ بیش از دو رقم اعشار رد می‌شود، گرد نمی‌شود).
            await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listing.ListingId, dto.Quantity, cancellationToken);

            var cart = await GetOrCreateCartAsync(userId, sessionId, cancellationToken);

            var existing = cart.Items.FirstOrDefault(i => i.ListingId == dto.ListingId);
            var newQuantity = (existing?.Quantity ?? 0) + dto.Quantity;

            if (existing is not null)
                await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listing.ListingId, newQuantity, cancellationToken);

            if (newQuantity > MaxLineQuantity)
                throw new BusinessException($"حداکثر تعداد هر قلم {MaxLineQuantity} است.", "QUANTITY_LIMIT_EXCEEDED");

            await EnsureStockAsync(dto.ListingId, newQuantity, cancellationToken);

            if (existing is null)
            {
                var item = new CartItem
                {
                    CartId = cart.CartId,
                    ListingId = listing.ListingId,
                    // Phase 6: واریانت از روی Listing snapshot می‌شود.
                    VariantId = listing.VariantId,
                    Quantity = dto.Quantity,
                    UnitPrice = listing.Price,
                    AddedAt = UtcNow
                };

                await _unitOfWork.Repository<CartItem>().AddAsync(item, cancellationToken);
                cart.Items.Add(item);
            }
            else
            {
                existing.Quantity = newQuantity;
                _unitOfWork.Repository<CartItem>().Update(existing);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Listing {ListingId} x{Quantity} added to cart {CartId}",
                dto.ListingId, dto.Quantity, cart.CartId);

            return await MapCartAsync(cart, cancellationToken);
        }

        public async Task<CartDto> UpdateQuantityAsync(
            int? userId,
            string? sessionId,
            int listingId,
            decimal quantity,
            CancellationToken cancellationToken = default)
        {
            if (quantity <= 0)
                return await RemoveItemAsync(userId, sessionId, listingId, cancellationToken);

            if (quantity > MaxLineQuantity)
                throw new BusinessException($"حداکثر تعداد هر قلم {MaxLineQuantity} است.", "QUANTITY_LIMIT_EXCEEDED");

            var cart = await FindCartAsync(userId, sessionId, tracking: true, cancellationToken);
            var item = cart?.Items.FirstOrDefault(i => i.ListingId == listingId);

            if (cart is null || item is null)
                throw new NotFoundException("این قلم در سبد خرید نیست.", "CART_ITEM_NOT_FOUND");

            await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listingId, quantity, cancellationToken);
            await EnsureStockAsync(listingId, quantity, cancellationToken);

            item.Quantity = quantity;
            _unitOfWork.Repository<CartItem>().Update(item);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return await MapCartAsync(cart, cancellationToken);
        }

        public async Task<CartDto> RemoveItemAsync(
            int? userId,
            string? sessionId,
            int listingId,
            CancellationToken cancellationToken = default)
        {
            var cart = await FindCartAsync(userId, sessionId, tracking: true, cancellationToken);
            var item = cart?.Items.FirstOrDefault(i => i.ListingId == listingId);

            if (cart is null || item is null)
                throw new NotFoundException("این قلم در سبد خرید نیست.", "CART_ITEM_NOT_FOUND");

            _unitOfWork.Repository<CartItem>().Delete(item);
            cart.Items.Remove(item);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return await MapCartAsync(cart, cancellationToken);
        }

        public async Task ClearCartAsync(
            int? userId,
            string? sessionId,
            CancellationToken cancellationToken = default)
        {
            var cart = await FindCartAsync(userId, sessionId, tracking: true, cancellationToken);
            if (cart is null || cart.Items.Count == 0)
                return;

            foreach (var item in cart.Items.ToList())
            {
                _unitOfWork.Repository<CartItem>().Delete(item);
                cart.Items.Remove(item);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Cart {CartId} cleared", cart.CartId);
        }

        public async Task<CartDto> MergeAnonymousCartAsync(
            string sessionId,
            int userId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                return await GetCartAsync(userId, null, cancellationToken);

            var anonymousCart = await FindCartAsync(null, sessionId, tracking: true, cancellationToken);
            if (anonymousCart is null || anonymousCart.Items.Count == 0)
                return await GetCartAsync(userId, null, cancellationToken);

            var userCart = await GetOrCreateCartAsync(userId, null, cancellationToken);

            // ابتدا همه را اعتبارسنجی می‌کنیم؛ اگر یکی ناموجود بود، هیچ‌چیز تغییر نمی‌کند.
            var planned = anonymousCart.Items
                .Select(i => new
                {
                    i.ListingId,
                    Quantity = i.Quantity + (userCart.Items.FirstOrDefault(u => u.ListingId == i.ListingId)?.Quantity ?? 0)
                })
                .ToList();

            foreach (var entry in planned)
            {
                // Batch 45c: سبد مهمانِ پیش از 45c ممکن است مقدار کسری برای کالای عددی داشته باشد؛ ادغام آن را منتقل نمی‌کند.
                await ListingQuantityRule.EnsureValidAsync(_unitOfWork, entry.ListingId, entry.Quantity, cancellationToken);

                if (entry.Quantity > MaxLineQuantity)
                    throw new BusinessException($"حداکثر تعداد هر قلم {MaxLineQuantity} است.", "QUANTITY_LIMIT_EXCEEDED");

                await EnsureStockAsync(entry.ListingId, entry.Quantity, cancellationToken);
            }

            foreach (var item in anonymousCart.Items.ToList())
            {
                var existing = userCart.Items.FirstOrDefault(u => u.ListingId == item.ListingId);

                if (existing is null)
                {
                    item.CartId = userCart.CartId;
                    item.Cart = userCart;
                    userCart.Items.Add(item);
                    _unitOfWork.Repository<CartItem>().Update(item);
                }
                else
                {
                    existing.Quantity += item.Quantity;
                    _unitOfWork.Repository<CartItem>().Update(existing);
                    _unitOfWork.Repository<CartItem>().Delete(item);
                }
            }

            // ابتدا جابه‌جایی اقلام ذخیره می‌شود، بعد سبد خالی مهمان حذف می‌شود؛
            // وگرنه cascade ممکن است اقلام منتقل‌شده را هم پاک کند.
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _unitOfWork.Repository<Cart>().Delete(anonymousCart);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Anonymous cart {SessionId} merged into cart {CartId}",
                sessionId, userCart.CartId);

            return await MapCartAsync(userCart, cancellationToken);
        }

        /// <summary>
        /// Batch 63 — پیش‌فاکتور سبد. هیچ ردیفی نوشته نمی‌شود: نه سفارش، نه رزرو موجودی، نه افزایش
        /// شمارندهٔ کوپن. همان اعتبارسنجی‌های checkout اجرا می‌شوند تا عددی که کاربر می‌بیند با عددی که
        /// پرداخت می‌کند یکی باشد (ارسال هر بسته، سقف کوپن و کمترین مبلغ درگاه).
        /// </summary>
        public async Task<CartQuoteDto> QuoteAsync(
            int? userId,
            string? sessionId,
            CartQuoteRequest dto,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(dto);

            var cart = await FindCartAsync(userId, sessionId, tracking: false, cancellationToken);

            if (cart is null || cart.Items.Count == 0)
                throw new BusinessException("سبد خرید خالی است.", "CART_EMPTY");

            var listings = await LoadAndValidateItemsAsync(cart, cancellationToken);

            var customerId = userId.HasValue
                ? (await _unitOfWork.Repository<Customer>()
                    .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId.Value), cancellationToken))?.CustomerId
                : null;

            var shippingFeePerParcel = await ResolveShippingFeePerParcelAsync(dto.ShippingMethodId, cancellationToken);
            var coupon = await ResolveCouponAsync(dto.CouponCode, customerId, cart, listings, cancellationToken);

            var groups = cart.Items
                .GroupBy(i => listings[i.ListingId].SellerId)
                .Select(g =>
                {
                    var subTotal = g.Sum(i => RialMoney.LineTotal(i.Quantity, listings[i.ListingId].Price));
                    var rate = listings[g.First().ListingId].Seller?.CommissionRate ?? _commissionSettings.DefaultRate;
                    return new PricingGroupInput(g.Key, subTotal, rate);
                })
                .ToList();

            var pricing = _pricingService.Calculate(new PricingRequest(
                groups,
                shippingFeePerParcel,
                coupon?.Pricing,
                _gatewaySettings.MinimumAmountRial));

            var cartDto = await MapCartAsync(cart, cancellationToken);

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
                    "برای نهایی‌کردن سفارش باید وارد حساب کاربری شوید.", "CHECKOUT_REQUIRES_LOGIN");

            var idempotencyKey = NormalizeIdempotencyKey(dto.IdempotencyKey);

            // Batch 63: با addressId آدرس ذخیره‌شده (پس از سنجش مالکیت) snapshot می‌شود؛ بدون آن
            // همان مسیر متنی قبلی است و هر سه فیلد الزامی می‌مانند.
            string shippingFullName;
            string shippingAddress;
            string? shippingProvince;
            string? shippingCity;
            string? shippingPostalCode;

            if (dto.AddressId.HasValue)
            {
                if (string.IsNullOrWhiteSpace(dto.ShippingPhoneNumber))
                    throw new BusinessException("اطلاعات ارسال سفارش کامل نیست.", "CHECKOUT_SHIPPING_REQUIRED");

                var snapshot = await ResolveAddressSnapshotAsync(userId.Value, dto.AddressId.Value, cancellationToken);
                shippingFullName = snapshot.FullName;
                shippingAddress = snapshot.Address;
                shippingProvince = snapshot.Province;
                shippingCity = snapshot.City;
                shippingPostalCode = snapshot.PostalCode;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(dto.ShippingFullName)
                    || string.IsNullOrWhiteSpace(dto.ShippingAddress)
                    || string.IsNullOrWhiteSpace(dto.ShippingPhoneNumber))
                    throw new BusinessException("اطلاعات ارسال سفارش کامل نیست.", "CHECKOUT_SHIPPING_REQUIRED");

                shippingFullName = dto.ShippingFullName;
                shippingAddress = dto.ShippingAddress;
                shippingProvince = dto.ShippingProvince;
                shippingCity = dto.ShippingCity;
                shippingPostalCode = dto.ShippingPostalCode;
            }

            // Batch 48b: شمارهٔ تحویل‌گیرنده فقط به شکل استاندارد 09… روی سفارش ذخیره می‌شود.
            var shippingPhone = IranianPhoneNumber.NormalizeOrThrow(dto.ShippingPhoneNumber);

            var customer = await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(
                    new Spec<Customer>().Where(c => c.UserId == userId.Value),
                    cancellationToken);

            if (customer is null)
            {
                // M7.11: Fallback auto-provision Customer profile for legacy users
                customer = new Customer { UserId = userId.Value };
                await _unitOfWork.Repository<Customer>().AddAsync(customer, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            // M7.13: Idempotent checkout replay check (runs BEFORE cart empty check)
            if (idempotencyKey is not null)
            {
                var existingOrder = await _unitOfWork.Repository<Order>()
                    .FirstOrDefaultAsync(new Spec<Order>().Where(o => o.CustomerId == customer.CustomerId && o.IdempotencyKey == idempotencyKey), cancellationToken);

                if (existingOrder != null)
                {
                    _logger.LogInformation("Idempotent checkout replay for key {Key}, order {OrderId}", idempotencyKey, existingOrder.OrderId);
                    return _mapper != null ? _mapper.Map<OrderDto>(existingOrder) : new OrderDto
                    {
                        OrderId = existingOrder.OrderId,
                        OrderDate = existingOrder.OrderDate,
                        TotalAmount = existingOrder.TotalAmount,
                        Status = existingOrder.Status,
                        ShippingFullName = existingOrder.ShippingFullName,
                        ShippingAddress = existingOrder.ShippingAddress,
                        ShippingPhoneNumber = existingOrder.ShippingPhoneNumber,
                        ShippingCost = existingOrder.ShippingCost,
                        DiscountAmount = existingOrder.DiscountAmount
                    };
                }
            }

            var cart = await FindCartAsync(userId, null, tracking: true, cancellationToken);

            if (cart is null || cart.Items.Count == 0)
                throw new BusinessException("سبد خرید خالی است.", "CART_EMPTY");

            // ---- اعتبارسنجی کامل پیش از ساخت سفارش ----
            // هدف: تا جای ممکن از سفارش نیمه‌کاره جلوگیری کنیم.
            var listings = await LoadAndValidateItemsAsync(cart, cancellationToken);

            // ---- محاسبه روش ارسال و تخفیف کوپن (M7.11 & M7.12) ----
            // Batch 6 (F-11): هزینهٔ ارسال فقط از روش ارسال روی سرور خوانده می‌شود. اگر دست‌کم یک
            // روش فعال وجود دارد، نفرستادن روش ارسال رد می‌شود؛ پیش‌تر همین حذف یک فیلد ارسال را رایگان می‌کرد.
            // Batch 45 (N4): BaseCost هزینهٔ هر بسته است؛ هر گروه فروشنده یک بسته (جمع در PricingService).
            var shippingFeePerParcel = await ResolveShippingFeePerParcelAsync(dto.ShippingMethodId, cancellationToken);

            var coupon = await ResolveCouponAsync(dto.CouponCode, customer.CustomerId, cart, listings, cancellationToken);
            var couponEntity = coupon?.Entity;
            var pricingCoupon = coupon?.Pricing;
            int? couponId = couponEntity?.CouponId;

            // ---- ساخت سفارش در یک تراکنش (R9) ----
            // بدون تراکنش، شکست در وسط کار یک سفارش نیمه‌کاره با موجودی رزروشده
            // باقی می‌گذاشت: پول و کالا از هم جدا می‌شدند.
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

                var itemsDto = cart.Items.OrderBy(i => i.CartItemId)
                    .Select(item => new AddOrderItemDto { ListingId = item.ListingId, Quantity = item.Quantity });

                result = await _orderService.AddItemsToOrderAsync(orderId, itemsDto, cancellationToken);

                // Batch 45 (FIN-04/06/09/10/14): تخفیف، ارسال هر بسته و سهم هر گروه فقط از PricingService می‌آید.
                var orderEntity = await _unitOfWork.Repository<Order>()
                    .FirstOrDefaultAsync(new Spec<Order>().Where(o => o.OrderId == orderId)
                        .Include(o => o.SellerGroups).Include(o => o.OrderItems).AsTracking(), cancellationToken);

                if (orderEntity != null)
                {
                    var groupsBySeller = orderEntity.SellerGroups.ToDictionary(g => g.SellerId);
                    var pricing = _pricingService.Calculate(new PricingRequest(
                        groupsBySeller.Values.Select(g => new PricingGroupInput(g.SellerId, g.SubTotal, g.CommissionRate)).ToList(),
                        shippingFeePerParcel,
                        pricingCoupon,
                        _gatewaySettings.MinimumAmountRial));

                    if (pricing.DiscountCappedByMinimumPayable)
                        _logger.LogInformation(
                            "Coupon {CouponId} discount on order {OrderId} capped to {Discount} IRR to keep the payable at the gateway minimum",
                            couponId, orderId, pricing.DiscountAmount);

                    orderEntity.ApplyDiscountsAndShipping(pricing.DiscountAmount, pricing.ShippingTotal, couponId, dto.ShippingMethodId);
                    if (orderEntity.TotalAmount != pricing.PayableTotal)
                        throw new InvalidOperationException(
                            $"Order {orderId} total {orderEntity.TotalAmount} differs from the priced total {pricing.PayableTotal}.");

                    foreach (var priced in pricing.Groups)
                    {
                        var group = groupsBySeller[priced.SellerId];
                        group.ApplyPricing(priced.DiscountAmount, priced.PlatformDiscountShare, priced.ShippingAmount);
                        if (group.CommissionAmount != priced.CommissionAmount || group.SellerPayable != priced.SellerPayable)
                            throw new InvalidOperationException(
                                $"Seller group {priced.SellerId} of order {orderId} does not match the priced settlement.");
                        _unitOfWork.Repository<OrderSellerGroup>().Update(group);
                    }

                    _unitOfWork.Repository<Order>().Update(orderEntity);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                    result = _mapper != null ? _mapper.Map<OrderDto>(orderEntity) : new OrderDto
                    {
                        OrderId = orderEntity.OrderId,
                        OrderDate = orderEntity.OrderDate,
                        TotalAmount = orderEntity.TotalAmount,
                        Status = orderEntity.Status,
                        ShippingFullName = orderEntity.ShippingFullName,
                        ShippingAddress = orderEntity.ShippingAddress,
                        ShippingPhoneNumber = orderEntity.ShippingPhoneNumber,
                        ShippingCost = orderEntity.ShippingCost,
                        DiscountAmount = orderEntity.DiscountAmount
                    };
                }

                // افزایش شمارنده استفاده از کوپن (M7.12)
                if (couponEntity != null)
                {
                    couponEntity.UsedCount++;
                    _unitOfWork.Repository<Coupon>().Update(couponEntity);
                }

                // ---- پاک‌سازی سبد ----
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
                var existingOrder = await _unitOfWork.Repository<Order>()
                    .FirstOrDefaultAsync(new Spec<Order>().Where(o => o.CustomerId == customer.CustomerId && o.IdempotencyKey == idempotencyKey), cancellationToken);

                if (existingOrder != null)
                    return _mapper != null ? _mapper.Map<OrderDto>(existingOrder) : new OrderDto
                    {
                        OrderId = existingOrder.OrderId,
                        OrderDate = existingOrder.OrderDate,
                        TotalAmount = existingOrder.TotalAmount,
                        Status = existingOrder.Status,
                        ShippingFullName = existingOrder.ShippingFullName,
                        ShippingAddress = existingOrder.ShippingAddress,
                        ShippingPhoneNumber = existingOrder.ShippingPhoneNumber,
                        ShippingCost = existingOrder.ShippingCost,
                        DiscountAmount = existingOrder.DiscountAmount
                    };

                throw;
            }
            catch (DbUpdateConcurrencyException)
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw new ConflictException("سقف استفاده از کد تخفیف یا موجودی کالا به‌طور هم‌زمان توسط کاربر دیگری تغییر کرد.", "CONCURRENCY_CONFLICT");
            }
            catch
            {
                // با توکن لغوشده rollback هم لغو می‌شد و تراکنش باز می‌ماند.
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }

            _logger.LogInformation(
                "Cart {CartId} checked out into order {OrderId}",
                cart.CartId, orderId);

            return result;
        }
    }
}