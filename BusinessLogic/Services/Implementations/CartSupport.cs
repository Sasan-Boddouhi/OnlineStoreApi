using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// کوئری‌ها و کنترل‌های مشترک بین <see cref="CartService"/> و <see cref="CheckoutService"/>.
/// </summary>
internal static class CartSupport
{
    public static async Task<Cart?> FindCartAsync(
        IUnitOfWork unitOfWork,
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

        return await unitOfWork.Repository<Cart>().FirstOrDefaultAsync(spec, cancellationToken);
    }

    public static async Task<Dictionary<int, SellerProduct>> LoadListingsAsync(
        IUnitOfWork unitOfWork,
        IEnumerable<int> listingIds,
        CancellationToken cancellationToken)
    {
        var ids = listingIds.Distinct().ToList();
        if (ids.Count == 0)
            return new Dictionary<int, SellerProduct>();

        var spec = new Spec<SellerProduct>()
            .Where(l => ids.Contains(l.ListingId))
            .Include(l => l.Variant)
            .Include(l => l.Seller)
            .Include(l => l.PriceTiers);

        var listings = await unitOfWork.Repository<SellerProduct>().ListAsync(spec, cancellationToken);
        return listings.ToDictionary(l => l.ListingId);
    }

    public static async Task<Dictionary<int, (string Name, string? ImageUrl)>> LoadProductInfoAsync(
        IUnitOfWork unitOfWork,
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
        var products = await unitOfWork.Repository<Product>().ListAsync(spec, cancellationToken);

        return products.ToDictionary(
            p => p.ProductId,
            p => (p.Name, (string?)p.Images
                .OrderByDescending(i => i.IsPrimary)
                .ThenBy(i => i.SortOrder)
                .ThenBy(i => i.ProductImageId)
                .Select(i => i.Url)
                .FirstOrDefault()));
    }

    /// <summary>
    /// پیشنهاد فروش فقط وقتی قابل خرید است که خودش Active، فروشنده‌اش تأییدشده و فعال،
    /// و واریانت و محصولش هم فعال باشند (Batch 6 / F-15).
    /// </summary>
    public static async Task EnsureListingPurchasableAsync(
        IUnitOfWork unitOfWork,
        SellerProduct listing,
        string message,
        CancellationToken cancellationToken)
    {
        var purchasable =
            listing.Status == SellerProductStatus.Active &&
            listing.Seller != null &&
            listing.Seller.Status == SellerStatus.Approved &&
            listing.Seller.IsActive &&
            await unitOfWork.Repository<ProductVariant>().AnyAsync(
                v => v.VariantId == listing.VariantId && v.IsActive && v.Product.IsActive,
                cancellationToken);

        if (!purchasable)
            throw new ConflictException(message, "LISTING_NOT_AVAILABLE");
    }

    public static async Task EnsureStockAsync(
        IUnitOfWork unitOfWork,
        IInventoryService inventoryService,
        int listingId,
        decimal quantity,
        CancellationToken cancellationToken)
    {
        var listing = await unitOfWork.Repository<SellerProduct>()
            .FirstOrDefaultAsync(
                new Spec<SellerProduct>()
                    .Where(l => l.ListingId == listingId)
                    .Include(l => l.Seller),
                cancellationToken);

        if (listing is null)
            throw new ConflictException("این پیشنهاد فروش در حال حاضر فعال نیست.", "LISTING_NOT_AVAILABLE");

        await EnsureListingPurchasableAsync(unitOfWork, listing, "این پیشنهاد فروش در حال حاضر فعال نیست.", cancellationToken);

        var available = await inventoryService.GetAvailableAsync(listingId, cancellationToken);
        if (available < quantity)
            throw new ConflictException("موجودی کافی نیست.", "INSUFFICIENT_STOCK");
    }

    /// <summary>
    /// قیمت نمایشی سبد را از Listing فعلی (و مجموع را با گرد کردن Whole-Rial) محاسبه می‌کند.
    /// </summary>
    public static async Task<CartDto> MapCartAsync(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        Cart cart,
        CancellationToken cancellationToken,
        Dictionary<int, SellerProduct>? preloadedListings = null)
    {
        var listings = preloadedListings
            ?? await LoadListingsAsync(unitOfWork, cart.Items.Select(i => i.ListingId), cancellationToken);
        var productInfo = await LoadProductInfoAsync(unitOfWork, listings, cancellationToken);

        var items = cart.Items
            .OrderBy(i => i.CartItemId)
            .Select(i =>
            {
                listings.TryGetValue(i.ListingId, out var listing);
                var unitPrice = listing?.ResolveUnitPrice(i.Quantity) ?? i.UnitPrice;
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
                    VariantName = listing?.Variant?.Name ?? listing?.Variant?.Sku,
                    UnitPrice = unitPrice,
                    Quantity = i.Quantity,
                    LineTotal = RialMoney.LineTotal(i.Quantity, unitPrice)
                };
            })
            .ToList();

        var cartDto = mapper.Map<CartDto>(cart);
        cartDto.Items = items;
        cartDto.TotalItems = items.Count;
        cartDto.TotalAmount = items.Sum(i => i.LineTotal);
        return cartDto;
    }
}