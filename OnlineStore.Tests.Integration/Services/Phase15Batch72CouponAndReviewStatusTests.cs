using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Review;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Services;

/// <summary>
/// Batch 72 — کوپن زمان‌دار و مبلغ ثابت، و وضعیت سه‌حالتهٔ نظر.
///  • کوپنی که هنوز آغاز نشده پذیرفته نمی‌شود (<c>COUPON_NOT_STARTED</c>، 422).
///  • تخفیف ثابت بزرگ‌تر از جمع اقلام، مبلغ قابل پرداخت را منفی نمی‌کند.
///  • نظر ردشده در صف بازبینی نمی‌آید و در کش امتیاز شمرده نمی‌شود.
/// </summary>
public class Phase15Batch72CouponAndReviewStatusTests : ControllerIntegrationTestBase
{
    private ICartService CartService => GetService<ICartService>();
    private ICheckoutService CheckoutService => GetService<ICheckoutService>();
    private IReviewService ReviewService => GetService<IReviewService>();
    private IReviewRatingCacheService RatingCache => GetService<IReviewRatingCacheService>();
    private AppDbContext DbContext => GetService<AppDbContext>();
    private DateTime ClockNow => Factory.Clock.GetUtcNow().UtcDateTime;

    public Phase15Batch72CouponAndReviewStatusTests(IntegrationTestFactory<Program> factory) : base(factory)
    {
        Factory.Clock.SetUtcNow(DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Coupon_ThatHasNotStartedYet_IsRejected()
    {
        var coupon = await AddCouponAsync(type: CouponDiscountType.Percentage, percentage: 10m,
            startsAtUtc: ClockNow.AddDays(1));
        var (buyer, _) = await SeedBuyerWithItemAsync(price: 100_000m);

        var act = () => CheckoutService.QuoteAsync(buyer.UserId, null, new CartQuoteRequest { CouponCode = coupon.Code });

        var ex = await act.Should().ThrowAsync<UnprocessableEntityException>();
        ex.Which.Code.Should().Be("COUPON_NOT_STARTED");
    }

    [Fact]
    public async Task Coupon_ThatStartedInThePast_IsApplied()
    {
        var coupon = await AddCouponAsync(type: CouponDiscountType.Percentage, percentage: 10m,
            startsAtUtc: ClockNow.AddDays(-1));
        var (buyer, _) = await SeedBuyerWithItemAsync(price: 100_000m);

        var quote = await CheckoutService.QuoteAsync(buyer.UserId, null, new CartQuoteRequest { CouponCode = coupon.Code });

        quote.DiscountAmount.Should().Be(10_000m);
        quote.PayableTotal.Should().Be(90_000m);
    }

    [Fact]
    public async Task Coupon_TimeTravelWithClock_RespectsStartsAtAndExpiresAt()
    {
        var t0 = new DateTimeOffset(2020, 6, 1, 10, 0, 0, TimeSpan.Zero);
        Factory.Clock.SetUtcNow(t0);

        var coupon = await AddCouponAsync(
            type: CouponDiscountType.Percentage,
            percentage: 10m,
            startsAtUtc: t0.UtcDateTime.AddDays(1),
            expiresAtUtc: t0.UtcDateTime.AddDays(3));
        var (buyer, _) = await SeedBuyerWithItemAsync(price: 100_000m);

        var beforeStart = () => CheckoutService.QuoteAsync(buyer.UserId, null, new CartQuoteRequest { CouponCode = coupon.Code });
        (await beforeStart.Should().ThrowAsync<UnprocessableEntityException>()).Which.Code.Should().Be("COUPON_NOT_STARTED");

        Factory.Clock.Advance(TimeSpan.FromDays(2));
        var during = await CheckoutService.QuoteAsync(buyer.UserId, null, new CartQuoteRequest { CouponCode = coupon.Code });
        during.DiscountAmount.Should().Be(10_000m);

        Factory.Clock.Advance(TimeSpan.FromDays(2));
        var afterExpiry = () => CheckoutService.QuoteAsync(buyer.UserId, null, new CartQuoteRequest { CouponCode = coupon.Code });
        (await afterExpiry.Should().ThrowAsync<UnprocessableEntityException>()).Which.Code.Should().Be("COUPON_EXPIRED");
    }

    [Fact]
    public async Task AddItem_StampsAddedAtFromInjectedClock()
    {
        var fixedTime = new DateTimeOffset(2020, 5, 1, 12, 34, 56, TimeSpan.Zero);
        Factory.Clock.SetUtcNow(fixedTime);

        var (buyer, _) = await CreateCustomerAsync();
        var seller = await CreateSellerAsync();
        var listingId = await CreateListingAsync(seller, 100_000m);

        SetCurrentUser(buyer.UserId, "Customer");
        var cart = await CartService.AddItemAsync(buyer.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });
        DbContext.ChangeTracker.Clear();

        var storedItem = await DbContext.CartItem.AsNoTracking().SingleAsync(i => i.CartId == cart.CartId);
        storedItem.AddedAt.Should().Be(fixedTime.UtcDateTime);
    }

    [Fact]
    public async Task FixedAmountCoupon_LargerThanTheItems_DoesNotMakeTheTotalNegative()
    {
        var coupon = await AddCouponAsync(type: CouponDiscountType.FixedAmount, fixedAmount: 500_000m);
        var (buyer, _) = await SeedBuyerWithItemAsync(price: 100_000m);

        var quote = await CheckoutService.QuoteAsync(buyer.UserId, null, new CartQuoteRequest { CouponCode = coupon.Code });

        // سقف کمترین مبلغ درگاه (۱۰٬۰۰۰ ریال) جلوی تخفیف را می‌گیرد: قابل پرداخت هرگز منفی یا زیر حداقل نمی‌شود.
        quote.DiscountAmount.Should().Be(90_000m, "تخفیف تا جایی می‌خورد که قابل پرداخت در حداقل درگاه بماند");
        quote.DiscountCappedByMinimumPayable.Should().BeTrue();
        quote.PayableTotal.Should().Be(10_000m, "مبلغ قابل پرداخت صفر یا منفی نمی‌شود");
    }

    [Fact]
    public async Task FixedAmountCoupon_AppliesTheFixedRialAmount_AndRecordsItOnTheOrder()
    {
        var coupon = await AddCouponAsync(type: CouponDiscountType.FixedAmount, fixedAmount: 30_000m);
        var (buyer, _) = await SeedBuyerWithItemAsync(price: 100_000m);

        var order = await CheckoutService.CheckoutAsync(buyer.UserId, null, new CheckoutDto
        {
            ShippingFullName = "B72 Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = "09120000000",
            CouponCode = coupon.Code
        });

        order.DiscountAmount.Should().Be(30_000m);
        order.TotalAmount.Should().Be(70_000m);

        DbContext.ChangeTracker.Clear();
        var stored = await DbContext.Coupon.AsNoTracking().SingleAsync(c => c.CouponId == coupon.CouponId);
        stored.UsedCount.Should().Be(1);
    }

    [Fact]
    public async Task RejectedReview_LeavesThePendingQueue_AndIsNotCountedInTheRating()
    {
        var (buyer, customer) = await SeedBuyerWithItemAsync(price: 100_000m);
        var product = await SeedProductAsync();
        var orderItem = await SeedDeliveredOrderItemAsync(buyer.UserId, customer.CustomerId, product.ProductId);

        var review = new ProductReview
        {
            ProductId = product.ProductId,
            CustomerId = customer.CustomerId,
            OrderItemId = orderItem.OrderItemId,
            Rating = 5,
            Comment = "B72 review",
            Status = ReviewStatus.Pending
        };
        DbContext.ProductReview.Add(review);
        await DbContext.SaveChangesAsync();
        DbContext.ChangeTracker.Clear();

        var pending = await ReviewService.GetPendingProductReviewsAsync();
        pending.Items.Should().ContainSingle(r => r.ProductReviewId == review.ProductReviewId);

        await ReviewService.RejectProductReviewAsync(review.ProductReviewId);
        DbContext.ChangeTracker.Clear();

        var afterReject = await ReviewService.GetPendingProductReviewsAsync();
        afterReject.Items.Should().NotContain(r => r.ProductReviewId == review.ProductReviewId,
            "نظر ردشده دوباره در صف بازبینی نمی‌آید");

        var publicList = await ReviewService.GetProductReviewsAsync(product.ProductId);
        publicList.Items.Should().BeEmpty("فقط نظر تأییدشده عمومی است");

        var stored = await DbContext.ProductReview.AsNoTracking().SingleAsync(r => r.ProductReviewId == review.ProductReviewId);
        stored.Status.Should().Be(ReviewStatus.Rejected);

        await RatingCache.RecalculateProductAsync(product.ProductId);
        var rated = await DbContext.Product.AsNoTracking().SingleAsync(p => p.ProductId == product.ProductId);
        rated.ReviewCount.Should().Be(0);
        rated.AverageRating.Should().Be(0d);
    }

    [Fact]
    public async Task ApprovedReview_ShowsUpInThePublicList_WithIsApprovedForOneRelease()
    {
        var (buyer, customer) = await SeedBuyerWithItemAsync(price: 100_000m);
        var product = await SeedProductAsync();
        var orderItem = await SeedDeliveredOrderItemAsync(buyer.UserId, customer.CustomerId, product.ProductId);

        var review = new ProductReview
        {
            ProductId = product.ProductId,
            CustomerId = customer.CustomerId,
            OrderItemId = orderItem.OrderItemId,
            Rating = 4,
            Comment = "B72 approved",
            Status = ReviewStatus.Pending
        };
        DbContext.ProductReview.Add(review);
        await DbContext.SaveChangesAsync();
        DbContext.ChangeTracker.Clear();

        await ReviewService.ApproveProductReviewAsync(review.ProductReviewId);
        DbContext.ChangeTracker.Clear();

        var publicList = await ReviewService.GetProductReviewsAsync(product.ProductId);
        publicList.Items.Should().ContainSingle();
        publicList.Items[0].Status.Should().Be(ReviewStatus.Approved);
        publicList.Items[0].IsApproved.Should().BeTrue("isApproved برای یک نسخه از status مشتق می‌شود");

        var rated = await DbContext.Product.AsNoTracking().SingleAsync(p => p.ProductId == product.ProductId);
        rated.ReviewCount.Should().Be(1);
        rated.AverageRating.Should().Be(4d);
    }

    // ==================== helpers ====================

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    private async Task<Coupon> AddCouponAsync(
        CouponDiscountType type,
        decimal percentage = 0m,
        decimal? fixedAmount = null,
        DateTime? startsAtUtc = null,
        DateTime? expiresAtUtc = null)
    {
        var coupon = new Coupon
        {
            Code = $"B72{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
            DiscountType = type,
            DiscountPercentage = percentage,
            FixedAmount = fixedAmount,
            StartsAtUtc = startsAtUtc,
            ExpiresAtUtc = expiresAtUtc,
            IsActive = true
        };
        DbContext.Coupon.Add(coupon);
        await DbContext.SaveChangesAsync();
        DbContext.ChangeTracker.Clear();
        return coupon;
    }

    private async Task<(User User, Customer Customer)> SeedBuyerWithItemAsync(decimal price)
    {
        var (buyer, customer) = await CreateCustomerAsync();
        var seller = await CreateSellerAsync();
        var listingId = await CreateListingAsync(seller, price);

        SetCurrentUser(buyer.UserId, "Customer");
        await CartService.AddItemAsync(buyer.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });
        DbContext.ChangeTracker.Clear();

        return (buyer, customer);
    }

    private async Task<Product> SeedProductAsync()
    {
        var product = new Product
        {
            Name = $"B72-{Guid.NewGuid():N}"[..30],
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        DbContext.Product.Add(product);
        await DbContext.SaveChangesAsync();
        return product;
    }

    /// <summary>سفارش تحویل‌شدهٔ یک‌قلمی برای اثبات خرید در ثبت نظر.</summary>
    private async Task<OrderItem> SeedDeliveredOrderItemAsync(int userId, int customerId, int productId)
    {
        var seller = await CreateSellerAsync();
        var variant = new ProductVariant { ProductId = productId, Name = "Default", IsActive = true };
        DbContext.ProductVariant.Add(variant);
        await DbContext.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = 100_000m,
            Status = SellerProductStatus.Active
        };
        DbContext.SellerProduct.Add(listing);
        await DbContext.SaveChangesAsync();

        var order = new Order
        {
            CustomerId = customerId,
            ShippingFullName = "B72 Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = "09120000000",
            OrderNumber = $"OSZ{Guid.NewGuid():N}"[..12]
        };
        order.Confirm();
        order.MarkShipped();
        order.MarkDelivered();
        DbContext.Order.Add(order);
        await DbContext.SaveChangesAsync();

        var item = new OrderItem(productId, 1m, 100_000m)
        {
            OrderId = order.OrderId,
            ListingId = listing.ListingId,
            VariantId = variant.VariantId,
            ProductName = $"B72-{productId}"
        };
        DbContext.OrderItem.Add(item);
        await DbContext.SaveChangesAsync();
        DbContext.ChangeTracker.Clear();

        return item;
    }

    private async Task<(User User, Customer Customer)> CreateCustomerAsync()
    {
        var user = new User
        {
            FirstName = "B72",
            LastName = "User",
            PhoneNumber = $"09{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        DbContext.User.Add(user);
        await DbContext.SaveChangesAsync();

        var customer = new Customer { UserId = user.UserId };
        DbContext.Customer.Add(customer);
        await DbContext.SaveChangesAsync();

        return (user, customer);
    }

    private async Task<Seller> CreateSellerAsync()
    {
        var (sellerUser, _) = await CreateCustomerAsync();
        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B72Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        DbContext.Seller.Add(seller);
        await DbContext.SaveChangesAsync();
        return seller;
    }

    private async Task<int> CreateListingAsync(Seller seller, decimal price)
    {
        var product = await SeedProductAsync();
        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        DbContext.ProductVariant.Add(variant);
        await DbContext.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = price,
            Status = SellerProductStatus.Active
        };
        DbContext.SellerProduct.Add(listing);
        await DbContext.SaveChangesAsync();

        var warehouse = await DbContext.Warehouse.FirstAsync(w => w.SellerId == null);
        DbContext.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, 10m));
        await DbContext.SaveChangesAsync();
        DbContext.ChangeTracker.Clear();

        return listing.ListingId;
    }
}
