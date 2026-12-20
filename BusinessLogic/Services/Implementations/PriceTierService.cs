using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Listing;
using BusinessLogic.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 103): پیاده‌سازی پلکان‌های قیمت عمده‌فروشی.</summary>
public sealed class PriceTierService : IPriceTierService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;

    public PriceTierService(IUnitOfWork unitOfWork, ICurrentUserService currentUser)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<PriceTierDto>> GetByListingIdAsync(int listingId, CancellationToken cancellationToken = default)
    {
        if (!await _unitOfWork.Repository<SellerProduct>().AnyAsync(l => l.ListingId == listingId, cancellationToken))
            throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

        var tiers = await _unitOfWork.Repository<SellerProductPriceTier>()
            .ListAsync(
                new Spec<SellerProductPriceTier>()
                    .Where(t => t.ListingId == listingId),
                cancellationToken);

        return tiers
            .OrderBy(t => t.MinQuantity)
            .Select(MapDto)
            .ToList();
    }

    public async Task<IReadOnlyList<PriceTierDto>> ReplaceForListingAsync(
        int listingId,
        ReplacePriceTiersRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var listing = await _unitOfWork.Repository<SellerProduct>()
            .GetByIdAsync(listingId, cancellationToken)
            ?? throw new NotFoundException("پیشنهاد فروش یافت نشد.", "LISTING_NOT_FOUND");

        await EnsureCanManageListingAsync(listing, cancellationToken);

        var items = request.Tiers ?? new List<PriceTierItemInput>();
        var seenQuantities = new HashSet<decimal>();

        foreach (var item in items)
        {
            if (item.MinQuantity <= 0m)
                throw new UnprocessableEntityException("حداقل تعداد پلکان باید بزرگ‌تر از صفر باشد.", "VALIDATION_ERROR");

            if (item.UnitPrice <= 0m || !RialMoney.IsWhole(item.UnitPrice))
                throw new UnprocessableEntityException("قیمت واحد پلکان باید عدد صحیح و مثبت ریال باشد.", "VALIDATION_ERROR");

            if (!seenQuantities.Add(item.MinQuantity))
                throw new UnprocessableEntityException("حداقل تعداد در پلکان‌های قیمت نباید تکراری باشد.", "DUPLICATE_PRICE_TIER");
        }

        var existing = await _unitOfWork.Repository<SellerProductPriceTier>()
            .ListAsync(
                new Spec<SellerProductPriceTier>()
                    .Where(t => t.ListingId == listingId)
                    .AsTracking(),
                cancellationToken);

        foreach (var row in existing)
            _unitOfWork.Repository<SellerProductPriceTier>().Delete(row);

        var created = new List<SellerProductPriceTier>(items.Count);
        foreach (var item in items.OrderBy(i => i.MinQuantity))
        {
            var tier = new SellerProductPriceTier
            {
                ListingId = listingId,
                MinQuantity = item.MinQuantity,
                UnitPrice = item.UnitPrice
            };
            await _unitOfWork.Repository<SellerProductPriceTier>().AddAsync(tier, cancellationToken);
            created.Add(tier);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return created
            .OrderBy(t => t.MinQuantity)
            .Select(MapDto)
            .ToList();
    }

    private async Task EnsureCanManageListingAsync(SellerProduct listing, CancellationToken cancellationToken)
    {
        var userId = _currentUser.TryGetCurrentUserId()
            ?? throw new UnauthorizedException("برای ویرایش پلکان‌های قیمت باید وارد شوید.", "UNAUTHENTICATED");

        var seller = await _unitOfWork.Repository<Seller>()
            .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.UserId == userId), cancellationToken);

        if (seller is not null)
        {
            if (listing.SellerId != seller.SellerId)
                throw new ForbiddenException("این پیشنهاد فروش به شما تعلق ندارد.", "LISTING_NOT_OWNED");

            if (seller.Status != SellerStatus.Approved || !seller.IsActive)
                throw new ForbiddenException("فروشندهٔ تأییدنشده مجاز به ویرایش پلکان قیمت نیست.", "SELLER_NOT_APPROVED");

            return;
        }

        if (await _currentUser.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken))
            return;

        if (await _currentUser.HasPermissionAsync(PermissionCodes.CatalogProductsWrite, cancellationToken))
        {
            var listingSeller = await _unitOfWork.Repository<Seller>().GetByIdAsync(listing.SellerId, cancellationToken);
            if (listingSeller?.IsStoreDefault == true)
                return;
        }

        throw new ForbiddenException("برای ویرایش پلکان‌های قیمت این پیشنهاد فروش دسترسی ندارید.", "FORBIDDEN");
    }

    private static PriceTierDto MapDto(SellerProductPriceTier t) => new()
    {
        SellerProductPriceTierId = t.SellerProductPriceTierId,
        ListingId = t.ListingId,
        MinQuantity = t.MinQuantity,
        UnitPrice = t.UnitPrice
    };
}