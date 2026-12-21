using Application.Common.Helpers;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 17 (Batch 100) — سرویس تحلیلی و عملیاتی داشبورد ادمین.
/// همهٔ تاریخ‌ها بر مبنای <see cref="TimeProvider"/> و UTC هستند.
/// </summary>
public sealed class AdminAnalyticsService : IAdminAnalyticsService
{
    private const int DefaultWindowDays = 30;
    private const int MaxSeriesDays = 366;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public AdminAnalyticsService(IUnitOfWork unitOfWork, TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<AdminAnalyticsOverviewDto> GetOverviewAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
    {
        var (from, to) = ResolveDateRange(fromUtc, toUtc);

        var orders = await _unitOfWork.Repository<Order>()
            .Query()
            .AsNoTracking()
            .Where(o => o.OrderDate >= from && o.OrderDate <= to)
            .Select(o => new
            {
                o.Status,
                o.PaymentMethod,
                o.TotalAmount,
                o.DiscountAmount,
                o.ShippingCost,
                o.PaidAtUtc
            })
            .ToListAsync(cancellationToken);

        var paidOrders = orders
            .Where(o => o.PaidAtUtc.HasValue
                        || (o.PaymentMethod != OrderPaymentMethod.CashOnDelivery
                            && o.Status is OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Delivered))
            .ToList();

        var grossSales = paidOrders.Sum(o => o.TotalAmount);
        var discountsTotal = paidOrders.Sum(o => o.DiscountAmount);
        var shippingTotal = paidOrders.Sum(o => o.ShippingCost);

        var paymentRefunds = await _unitOfWork.Repository<Payment>()
            .Query()
            .AsNoTracking()
            .Where(p => p.State == PaymentState.Refunded && p.LastStateChangedAtUtc >= from && p.LastStateChangedAtUtc <= to)
            .Select(p => p.Amount)
            .ToListAsync(cancellationToken);

        var returnRefunds = await _unitOfWork.Repository<ReturnRequest>()
            .Query()
            .AsNoTracking()
            .Where(r => r.RefundedAtUtc.HasValue
                        && r.RefundedAtUtc.Value >= from
                        && r.RefundedAtUtc.Value <= to
                        && (r.RefundReference == null || !r.RefundReference.StartsWith("WALLET:")))
            .Select(r => r.RefundAmount)
            .ToListAsync(cancellationToken);

        var walletRefunds = await _unitOfWork.Repository<WalletTransaction>()
            .Query()
            .AsNoTracking()
            .Where(t => (t.Type == WalletTransactionType.OrderCancelRefund || t.Type == WalletTransactionType.ReturnRefund)
                        && t.CreatedAtUtc >= from && t.CreatedAtUtc <= to)
            .Select(t => t.AmountRial)
            .ToListAsync(cancellationToken);

        var refundsTotal = paymentRefunds.Sum() + returnRefunds.Sum() + walletRefunds.Sum();
        var netRevenue = Math.Max(0m, grossSales - refundsTotal);
        var aov = paidOrders.Count > 0 ? RialMoney.Round(grossSales / paidOrders.Count) : 0m;

        var newCustomers = await _unitOfWork.Repository<Customer>()
            .Query()
            .AsNoTracking()
            .CountAsync(c => c.CreatedOn >= from && c.CreatedOn <= to, cancellationToken);

        var activeProducts = await _unitOfWork.Repository<Product>()
            .Query()
            .AsNoTracking()
            .CountAsync(p => p.IsActive, cancellationToken);

        var lowStockCount = await _unitOfWork.Repository<Inventory>()
            .Query()
            .AsNoTracking()
            .CountAsync(i => i.IsActive
                             && i.Listing.Status == SellerProductStatus.Active
                             && i.Quantity <= i.MinimumStock,
                cancellationToken);

        var pendingReturns = await _unitOfWork.Repository<ReturnRequest>()
            .Query()
            .AsNoTracking()
            .CountAsync(r => r.Status == ReturnRequestStatus.Requested, cancellationToken);

        var pendingProductReviews = await _unitOfWork.Repository<ProductReview>()
            .Query()
            .AsNoTracking()
            .CountAsync(r => r.Status == ReviewStatus.Pending, cancellationToken);

        var pendingSellerReviews = await _unitOfWork.Repository<SellerReview>()
            .Query()
            .AsNoTracking()
            .CountAsync(r => r.Status == ReviewStatus.Pending, cancellationToken);

        var pendingProductQuestions = await _unitOfWork.Repository<ProductQuestion>()
            .Query()
            .AsNoTracking()
            .CountAsync(q => q.Status == ReviewStatus.Pending, cancellationToken);

        var pendingKyc = await _unitOfWork.Repository<Seller>()
            .Query()
            .AsNoTracking()
            .CountAsync(s => !s.IsStoreDefault && s.KycStatus == SellerKycStatus.Pending, cancellationToken);

        var pendingPayouts = await _unitOfWork.Repository<SellerPayout>()
            .Query()
            .AsNoTracking()
            .CountAsync(p => p.Status == PayoutStatus.Pending, cancellationToken);

        var failedOutbox = await _unitOfWork.Repository<OutboxMessage>()
            .Query()
            .AsNoTracking()
            .CountAsync(m => m.Status == OutboxMessageStatus.Failed, cancellationToken);

        return new AdminAnalyticsOverviewDto
        {
            FromUtc = from,
            ToUtc = to,
            TotalOrders = orders.Count,
            PaidOrders = paidOrders.Count,
            PendingOrders = orders.Count(o => o.Status == OrderStatus.Pending),
            ShippedOrders = orders.Count(o => o.Status == OrderStatus.Shipped),
            DeliveredOrders = orders.Count(o => o.Status == OrderStatus.Delivered),
            CancelledOrders = orders.Count(o => o.Status == OrderStatus.Cancelled),
            ReturnedOrders = orders.Count(o => o.Status == OrderStatus.Returned),
            GrossSalesRial = RialMoney.Round(grossSales),
            DiscountsTotalRial = RialMoney.Round(discountsTotal),
            ShippingTotalRial = RialMoney.Round(shippingTotal),
            RefundsTotalRial = RialMoney.Round(refundsTotal),
            NetRevenueRial = RialMoney.Round(netRevenue),
            AverageOrderValueRial = aov,
            NewCustomersCount = newCustomers,
            ActiveProductsCount = activeProducts,
            LowStockCount = lowStockCount,
            PendingOperations = new PendingOperationsSummaryDto
            {
                PendingReturnRequests = pendingReturns,
                PendingProductReviews = pendingProductReviews,
                PendingSellerReviews = pendingSellerReviews,
                PendingProductQuestions = pendingProductQuestions,
                PendingSellerKyc = pendingKyc,
                PendingPayouts = pendingPayouts,
                FailedOutboxMessages = failedOutbox
            }
        };
    }

    public async Task<IReadOnlyList<DailySalesPointDto>> GetSalesSeriesAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
    {
        var (from, to) = ResolveDateRange(fromUtc, toUtc);

        var startDay = from.Date;
        var endDay = to.Date;
        if ((endDay - startDay).TotalDays > MaxSeriesDays)
            throw new UnprocessableEntityException(
                $"بازهٔ سری زمانی فروش نمی‌تواند بیش از {MaxSeriesDays} روز باشد.",
                "INVALID_DATE_RANGE");

        var orders = await _unitOfWork.Repository<Order>()
            .Query()
            .AsNoTracking()
            .Where(o => o.OrderDate >= from && o.OrderDate <= to
                        && o.Status != OrderStatus.Cancelled
                        && o.Status != OrderStatus.Returned
                        && (o.PaidAtUtc != null
                            || (o.PaymentMethod != OrderPaymentMethod.CashOnDelivery
                                && (o.Status == OrderStatus.Processing
                                    || o.Status == OrderStatus.Shipped
                                    || o.Status == OrderStatus.Delivered))))
            .Select(o => new
            {
                o.OrderDate,
                o.TotalAmount,
                o.DiscountAmount,
                o.ShippingCost
            })
            .ToListAsync(cancellationToken);

        var grouped = orders
            .GroupBy(o => o.OrderDate.Date)
            .ToDictionary(g => g.Key, g => new DailySalesPointDto
            {
                DateUtc = DateTime.SpecifyKind(g.Key, DateTimeKind.Utc),
                OrdersCount = g.Count(),
                GrossSalesRial = RialMoney.Round(g.Sum(x => x.TotalAmount)),
                DiscountsTotalRial = RialMoney.Round(g.Sum(x => x.DiscountAmount)),
                ShippingTotalRial = RialMoney.Round(g.Sum(x => x.ShippingCost))
            });

        var series = new List<DailySalesPointDto>();
        for (var day = startDay; day <= endDay; day = day.AddDays(1))
        {
            series.Add(grouped.TryGetValue(day, out var point)
                ? point
                : new DailySalesPointDto
                {
                    DateUtc = DateTime.SpecifyKind(day, DateTimeKind.Utc),
                    OrdersCount = 0,
                    GrossSalesRial = 0m,
                    DiscountsTotalRial = 0m,
                    ShippingTotalRial = 0m
                });
        }

        return series;
    }

    public async Task<IReadOnlyList<AdminTopProductDto>> GetTopProductsAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int top = 10,
        CancellationToken cancellationToken = default)
    {
        var (from, to) = ResolveDateRange(fromUtc, toUtc);
        var limit = Math.Clamp(top, 1, 100);

        var rows = await _unitOfWork.Repository<OrderItem>()
            .Query()
            .AsNoTracking()
            .Where(oi => oi.Order.OrderDate >= from && oi.Order.OrderDate <= to
                         && oi.Order.Status != OrderStatus.Cancelled
                         && oi.Order.Status != OrderStatus.Returned
                         && (oi.Order.PaidAtUtc != null
                             || (oi.Order.PaymentMethod != OrderPaymentMethod.CashOnDelivery
                                 && (oi.Order.Status == OrderStatus.Processing
                                     || oi.Order.Status == OrderStatus.Shipped
                                     || oi.Order.Status == OrderStatus.Delivered))))
            .Select(oi => new
            {
                oi.OrderId,
                oi.ProductId,
                ProductName = oi.Product.Name,
                Slug = oi.Product.Slug,
                CategoryName = oi.Product.Category != null
                    ? oi.Product.Category.CategoryName
                    : (oi.Product.Subcategory != null && oi.Product.Subcategory.Category != null
                        ? oi.Product.Subcategory.Category.CategoryName
                        : string.Empty),
                oi.Quantity,
                oi.UnitPrice
            })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => new { r.ProductId, r.ProductName, r.Slug, r.CategoryName })
            .Select(g => new AdminTopProductDto
            {
                ProductId = g.Key.ProductId,
                ProductName = g.Key.ProductName,
                Slug = g.Key.Slug,
                CategoryName = g.Key.CategoryName,
                QuantitySold = g.Sum(x => x.Quantity),
                RevenueRial = RialMoney.Round(g.Sum(x => RialMoney.LineTotal(x.Quantity, x.UnitPrice))),
                OrderCount = g.Select(x => x.OrderId).Distinct().Count()
            })
            .OrderByDescending(x => x.RevenueRial)
            .ThenByDescending(x => x.QuantitySold)
            .Take(limit)
            .ToList();
    }

    public async Task<PagedResult<LowStockItemDto>> GetLowStockAsync(
        decimal? threshold = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (threshold is < 0m)
            throw new UnprocessableEntityException("آستانهٔ کمبود موجودی نمی‌تواند منفی باشد.", "VALIDATION_ERROR");

        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var baseQuery = _unitOfWork.Repository<Inventory>()
            .Query()
            .AsNoTracking()
            .Where(i => i.IsActive && i.Listing.Status == SellerProductStatus.Active);

        baseQuery = threshold.HasValue
            ? baseQuery.Where(i => i.Quantity <= threshold.Value)
            : baseQuery.Where(i => i.Quantity <= i.MinimumStock);

        var totalCount = await baseQuery.CountAsync(cancellationToken);

        // SQLite cannot ORDER BY decimal directly; sort by double in SQL.
        var items = await baseQuery
            .OrderBy(i => (double)i.Quantity)
            .ThenBy(i => i.InventoryId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new LowStockItemDto
            {
                ListingId = i.ListingId,
                VariantId = i.Listing.VariantId,
                VariantName = i.Listing.Variant.Name,
                Sku = i.Listing.Variant.Sku,
                ProductId = i.Listing.Variant.ProductId,
                ProductName = i.Listing.Variant.Product.Name,
                SellerId = i.Listing.SellerId,
                SellerStoreName = i.Listing.Seller.StoreName,
                WarehouseId = i.WarehouseId,
                WarehouseName = i.Warehouse.Name,
                AvailableQuantity = i.Quantity,
                MinimumStock = i.MinimumStock
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<LowStockItemDto>
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    private (DateTime From, DateTime To) ResolveDateRange(DateTime? fromUtc, DateTime? toUtc)
    {
        var to = toUtc ?? UtcNow;
        var from = fromUtc ?? to.AddDays(-DefaultWindowDays);

        if (from > to)
            throw new UnprocessableEntityException("بازهٔ زمانی نامعتبر است.", "INVALID_DATE_RANGE");

        return (from, to);
    }
}