using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Engagement;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.Products;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 16 (Batch 98) — پیاده‌سازی لیست علاقه‌مندی‌ها و اشتراک اطلاع‌رسانی موجودشدن کالا.</summary>
public sealed class EngagementService : IEngagementService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public EngagementService(IUnitOfWork unitOfWork, TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<WishlistItemDto>> GetMyWishlistAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        var items = await _unitOfWork.Repository<WishlistItem>().ListAsync(
            new Spec<WishlistItem>()
                .Where(w => w.UserId == userId)
                .OrderByDescending(w => w.CreatedAtUtc),
            cancellationToken);

        if (items.Count == 0)
            return Array.Empty<WishlistItemDto>();

        var productIds = items.Select(i => i.ProductId).Distinct().ToList();
        var products = (await _unitOfWork.Repository<Product>().ListAsync(
            new Spec<Product>().Where(p => productIds.Contains(p.ProductId) && p.IsActive),
            ProductQueryConfig.Projection,
            cancellationToken))
            .ToDictionary(p => p.ProductId);

        var result = new List<WishlistItemDto>(items.Count);
        foreach (var item in items)
        {
            if (!products.TryGetValue(item.ProductId, out var p))
                continue;

            result.Add(new WishlistItemDto
            {
                WishlistItemId = item.WishlistItemId,
                ProductId = p.ProductId,
                ProductName = p.Name,
                ProductSlug = p.Slug,
                PrimaryImageUrl = p.PrimaryImageUrl,
                MinPrice = p.MinPrice,
                InStock = p.InStock,
                CreatedAtUtc = item.CreatedAtUtc
            });
        }

        return result;
    }

    public async Task<WishlistItemDto> AddToWishlistAsync(
        int userId,
        int productId,
        CancellationToken cancellationToken = default)
    {
        var product = await _unitOfWork.Repository<Product>().FirstOrDefaultAsync(
            new Spec<Product>().Where(p => p.ProductId == productId && p.IsActive),
            ProductQueryConfig.Projection,
            cancellationToken)
            ?? throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var repo = _unitOfWork.Repository<WishlistItem>();
        var existing = await repo.FirstOrDefaultAsync(
            new Spec<WishlistItem>().Where(w => w.UserId == userId && w.ProductId == productId),
            cancellationToken);

        if (existing is null)
        {
            existing = new WishlistItem
            {
                UserId = userId,
                ProductId = productId,
                CreatedAtUtc = UtcNow
            };
            await repo.AddAsync(existing, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new WishlistItemDto
        {
            WishlistItemId = existing.WishlistItemId,
            ProductId = product.ProductId,
            ProductName = product.Name,
            ProductSlug = product.Slug,
            PrimaryImageUrl = product.PrimaryImageUrl,
            MinPrice = product.MinPrice,
            InStock = product.InStock,
            CreatedAtUtc = existing.CreatedAtUtc
        };
    }

    public async Task<bool> RemoveFromWishlistAsync(
        int userId,
        int productId,
        CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<WishlistItem>();
        var existing = await repo.FirstOrDefaultAsync(
            new Spec<WishlistItem>().Where(w => w.UserId == userId && w.ProductId == productId),
            cancellationToken);

        if (existing is null)
            return false;

        repo.Delete(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<StockAlertSubscriptionDto>> GetMyStockAlertsAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _unitOfWork.Repository<StockAlertSubscription>().ListAsync(
            new Spec<StockAlertSubscription>()
                .Where(s => s.UserId == userId)
                .Include(s => s.Variant)
                .OrderByDescending(s => s.CreatedAtUtc),
            cancellationToken);

        var productIds = rows.Where(r => r.Variant is not null).Select(r => r.Variant.ProductId).Distinct().ToList();
        var productNames = productIds.Count == 0
            ? new Dictionary<int, string>()
            : (await _unitOfWork.Repository<Product>().ListAsync(
                new Spec<Product>().Where(p => productIds.Contains(p.ProductId)),
                p => new { p.ProductId, p.Name },
                cancellationToken))
                .ToDictionary(p => p.ProductId, p => p.Name);

        return rows.Select(r => new StockAlertSubscriptionDto
        {
            StockAlertSubscriptionId = r.StockAlertSubscriptionId,
            VariantId = r.VariantId,
            ProductId = r.Variant?.ProductId ?? 0,
            ProductName = r.Variant is not null && productNames.TryGetValue(r.Variant.ProductId, out var name) ? name : string.Empty,
            VariantName = r.Variant?.Name,
            MaskedPhoneNumber = IranianPhoneNumber.Mask(r.PhoneNumber),
            CreatedAtUtc = r.CreatedAtUtc,
            NotifiedAtUtc = r.NotifiedAtUtc
        }).ToList();
    }

    public async Task<StockAlertSubscriptionDto> SubscribeStockAlertAsync(
        int? userId,
        int variantId,
        CreateStockAlertDto? dto,
        CancellationToken cancellationToken = default)
    {
        var variant = await _unitOfWork.Repository<ProductVariant>().FirstOrDefaultAsync(
            new Spec<ProductVariant>()
                .Where(v => v.VariantId == variantId && v.IsActive && v.Product.IsActive)
                .Include(v => v.Product),
            cancellationToken)
            ?? throw new NotFoundException("تنوع محصول یافت نشد.", "VARIANT_NOT_FOUND");

        string? rawPhone = dto?.PhoneNumber;
        if (string.IsNullOrWhiteSpace(rawPhone) && userId.HasValue)
        {
            var user = await _unitOfWork.Repository<User>().GetByIdAsync(userId.Value, cancellationToken);
            rawPhone = user?.PhoneNumber;
        }

        var normalizedPhone = IranianPhoneNumber.NormalizeOrThrow(rawPhone);

        var repo = _unitOfWork.Repository<StockAlertSubscription>();
        var existing = await repo.FirstOrDefaultAsync(
            new Spec<StockAlertSubscription>()
                .Where(s => s.PhoneNumber == normalizedPhone && s.VariantId == variantId && s.NotifiedAtUtc == null),
            cancellationToken);

        if (existing is null)
        {
            existing = new StockAlertSubscription
            {
                UserId = userId,
                PhoneNumber = normalizedPhone,
                VariantId = variantId,
                CreatedAtUtc = UtcNow
            };
            await repo.AddAsync(existing, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new StockAlertSubscriptionDto
        {
            StockAlertSubscriptionId = existing.StockAlertSubscriptionId,
            VariantId = variant.VariantId,
            ProductId = variant.ProductId,
            ProductName = variant.Product?.Name ?? string.Empty,
            VariantName = variant.Name,
            MaskedPhoneNumber = IranianPhoneNumber.Mask(existing.PhoneNumber),
            CreatedAtUtc = existing.CreatedAtUtc,
            NotifiedAtUtc = existing.NotifiedAtUtc
        };
    }

    public async Task<bool> UnsubscribeStockAlertAsync(
        int userId,
        int variantId,
        CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<StockAlertSubscription>();
        var existing = await repo.FirstOrDefaultAsync(
            new Spec<StockAlertSubscription>()
                .Where(s => s.UserId == userId && s.VariantId == variantId && s.NotifiedAtUtc == null),
            cancellationToken);

        if (existing is null)
            return false;

        repo.Delete(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}