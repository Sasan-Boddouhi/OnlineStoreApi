using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations
{
    /// <summary>
    /// Phase 4 / Batch 84 — مدیریت عملیات سبد خرید (نهایی‌سازی و پیش‌فاکتور در <see cref="CheckoutService"/> است).
    /// </summary>
    public sealed class CartService : ICartService
    {
        /// <summary>سقف تعداد هر قلم در سبد؛ جلوی ورودی‌های مخرب/اشتباه را می‌گیرد.</summary>
        internal const decimal MaxLineQuantity = 1000m;

        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<CartService> _logger;
        private readonly IInventoryService _inventoryService;
        private readonly IMapper _mapper;
        private readonly TimeProvider _timeProvider;

        private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

        public CartService(
            IUnitOfWork unitOfWork,
            ILogger<CartService> logger,
            IInventoryService inventoryService,
            IMapper mapper,
            TimeProvider? timeProvider = null)
        {
            _unitOfWork = unitOfWork;
            _logger = logger;
            _inventoryService = inventoryService;
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        private static void EnsureOwner(int? userId, string? sessionId)
        {
            if (!userId.HasValue && string.IsNullOrWhiteSpace(sessionId))
                throw new BusinessException(
                    "برای استفاده از سبد خرید یا وارد شوید یا شناسهٔ نشست را بفرستید.",
                    "CART_OWNER_REQUIRED");
        }

        private async Task<Cart> GetOrCreateCartAsync(
            int? userId,
            string? sessionId,
            CancellationToken cancellationToken)
        {
            EnsureOwner(userId, sessionId);

            var existing = await CartSupport.FindCartAsync(_unitOfWork, userId, sessionId, tracking: true, cancellationToken);
            if (existing is not null)
                return existing;

            var cart = new Cart
            {
                UserId = userId,
                SessionId = userId.HasValue ? null : sessionId
            };

            await _unitOfWork.Repository<Cart>().AddAsync(cart, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Cart {CartId} created for {Owner}",
                cart.CartId,
                userId.HasValue ? $"user {userId}" : $"session {sessionId}");
            return cart;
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

            await CartSupport.EnsureListingPurchasableAsync(
                _unitOfWork,
                listing,
                "این پیشنهاد فروش در حال حاضر فعال نیست.",
                cancellationToken);

            return listing;
        }

        public async Task<CartDto> GetCartAsync(
            int? userId,
            string? sessionId,
            CancellationToken cancellationToken = default)
        {
            var cart = await GetOrCreateCartAsync(userId, sessionId, cancellationToken);
            return await CartSupport.MapCartAsync(_unitOfWork, _mapper, cart, cancellationToken);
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

            await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listing.ListingId, dto.Quantity, cancellationToken);

            var cart = await GetOrCreateCartAsync(userId, sessionId, cancellationToken);

            var existing = cart.Items.FirstOrDefault(i => i.ListingId == dto.ListingId);
            var newQuantity = (existing?.Quantity ?? 0) + dto.Quantity;

            if (existing is not null)
                await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listing.ListingId, newQuantity, cancellationToken);

            if (newQuantity > MaxLineQuantity)
                throw new BusinessException($"حداکثر تعداد هر قلم {MaxLineQuantity} است.", "QUANTITY_LIMIT_EXCEEDED");

            await CartSupport.EnsureStockAsync(_unitOfWork, _inventoryService, dto.ListingId, newQuantity, cancellationToken);

            if (existing is null)
            {
                var item = new CartItem
                {
                    CartId = cart.CartId,
                    ListingId = listing.ListingId,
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
                dto.ListingId,
                dto.Quantity,
                cart.CartId);

            return await CartSupport.MapCartAsync(_unitOfWork, _mapper, cart, cancellationToken);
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

            var cart = await CartSupport.FindCartAsync(_unitOfWork, userId, sessionId, tracking: true, cancellationToken);
            var item = cart?.Items.FirstOrDefault(i => i.ListingId == listingId);

            if (cart is null || item is null)
                throw new NotFoundException("این قلم در سبد خرید نیست.", "CART_ITEM_NOT_FOUND");

            await ListingQuantityRule.EnsureValidAsync(_unitOfWork, listingId, quantity, cancellationToken);
            await CartSupport.EnsureStockAsync(_unitOfWork, _inventoryService, listingId, quantity, cancellationToken);

            item.Quantity = quantity;
            _unitOfWork.Repository<CartItem>().Update(item);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return await CartSupport.MapCartAsync(_unitOfWork, _mapper, cart, cancellationToken);
        }

        public async Task<CartDto> RemoveItemAsync(
            int? userId,
            string? sessionId,
            int listingId,
            CancellationToken cancellationToken = default)
        {
            var cart = await CartSupport.FindCartAsync(_unitOfWork, userId, sessionId, tracking: true, cancellationToken);
            var item = cart?.Items.FirstOrDefault(i => i.ListingId == listingId);

            if (cart is null || item is null)
                throw new NotFoundException("این قلم در سبد خرید نیست.", "CART_ITEM_NOT_FOUND");

            _unitOfWork.Repository<CartItem>().Delete(item);
            cart.Items.Remove(item);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return await CartSupport.MapCartAsync(_unitOfWork, _mapper, cart, cancellationToken);
        }

        public async Task ClearCartAsync(
            int? userId,
            string? sessionId,
            CancellationToken cancellationToken = default)
        {
            var cart = await CartSupport.FindCartAsync(_unitOfWork, userId, sessionId, tracking: true, cancellationToken);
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

            var anonymousCart = await CartSupport.FindCartAsync(_unitOfWork, null, sessionId, tracking: true, cancellationToken);
            if (anonymousCart is null || anonymousCart.Items.Count == 0)
                return await GetCartAsync(userId, null, cancellationToken);

            var userCart = await GetOrCreateCartAsync(userId, null, cancellationToken);

            var planned = anonymousCart.Items
                .Select(i => new
                {
                    i.ListingId,
                    Quantity = i.Quantity + (userCart.Items.FirstOrDefault(u => u.ListingId == i.ListingId)?.Quantity ?? 0)
                })
                .ToList();

            foreach (var entry in planned)
            {
                await ListingQuantityRule.EnsureValidAsync(_unitOfWork, entry.ListingId, entry.Quantity, cancellationToken);

                if (entry.Quantity > MaxLineQuantity)
                    throw new BusinessException($"حداکثر تعداد هر قلم {MaxLineQuantity} است.", "QUANTITY_LIMIT_EXCEEDED");

                await CartSupport.EnsureStockAsync(_unitOfWork, _inventoryService, entry.ListingId, entry.Quantity, cancellationToken);
            }

            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            try
            {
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

                await _unitOfWork.SaveChangesAsync(cancellationToken);

                _unitOfWork.Repository<Cart>().Delete(anonymousCart);
                await _unitOfWork.SaveChangesAsync(cancellationToken);

                await _unitOfWork.CommitTransactionAsync(cancellationToken);
            }
            catch
            {
                await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                throw;
            }

            _logger.LogInformation(
                "Anonymous cart {SessionId} merged into cart {CartId}",
                sessionId,
                userCart.CartId);

            return await CartSupport.MapCartAsync(_unitOfWork, _mapper, userCart, cancellationToken);
        }
    }
}