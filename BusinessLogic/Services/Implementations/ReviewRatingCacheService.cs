using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using Application.Interfaces.Services;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 9 (R33) — محاسبهٔ مجدد کش امتیاز.
///
/// فقط نظرات <c>Status == Approved</c> شمرده می‌شوند. نظرات تأییدشده با <see cref="IGenericRepository{T}.ListAsync"/>
/// بارگذاری شده و میانگین در حافظه با <c>reviews.Average(...)</c> محاسبه می‌شود.
/// </summary>
public sealed class ReviewRatingCacheService : IReviewRatingCacheService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<ReviewRatingCacheService> _logger;
    private readonly ICacheService? _cacheService;

    public ReviewRatingCacheService(
        IUnitOfWork unitOfWork,
        ILogger<ReviewRatingCacheService> logger,
        ICacheService? cacheService = null)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
        _cacheService = cacheService;
    }

    public async Task RecalculateProductAsync(int productId, CancellationToken cancellationToken = default)
    {
        var query = _unitOfWork.Repository<ProductReview>()
            .Query()
            .Where(r => r.ProductId == productId && r.Status == ReviewStatus.Approved);

        var count = await query.CountAsync(cancellationToken);
        var average = count == 0
            ? 0d
            : Math.Round(await query.AverageAsync(r => (double)r.Rating, cancellationToken), 2);

        var product = await _unitOfWork.Repository<Product>().GetByIdAsync(productId, cancellationToken);
        if (product is null)
            return;

        product.AverageRating = average;
        product.ReviewCount = count;

        _unitOfWork.Repository<Product>().Update(product);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (_cacheService != null)
        {
            await _cacheService.RemoveAsync($"products:{productId}", cancellationToken);
            await _cacheService.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
        }

        _logger.LogInformation(
            "Rating cache updated for product {ProductId}: {Average} / {Count}",
            productId, average, count);
    }

    public async Task RecalculateSellerAsync(int sellerId, CancellationToken cancellationToken = default)
    {
        var query = _unitOfWork.Repository<SellerReview>()
            .Query()
            .Where(r => r.SellerId == sellerId && r.Status == ReviewStatus.Approved);

        var count = await query.CountAsync(cancellationToken);
        var average = count == 0
            ? 0d
            : Math.Round(await query.AverageAsync(r => (double)r.Rating, cancellationToken), 2);

        var seller = await _unitOfWork.Repository<Seller>().GetByIdAsync(sellerId, cancellationToken);
        if (seller is null)
            return;

        seller.AverageRating = average;
        seller.ReviewCount = count;

        _unitOfWork.Repository<Seller>().Update(seller);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Rating cache updated for seller {SellerId}: {Average} / {Count}",
            sellerId, average, count);
    }
}