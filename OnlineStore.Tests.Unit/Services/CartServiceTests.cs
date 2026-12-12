using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using DataLayer.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace OnlineStore.Tests.Unit.Services;

/// <summary>Batch 72b — ساعت تزریق‌شدهٔ کوپن و زمان افزودن قلم در سبد خرید با FakeTimeProvider.</summary>
public class CartServiceTests : IDisposable
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2020, 6, 1, 10, 0, 0, TimeSpan.Zero));
    private readonly List<AppDbContext> _contexts = new();

    private AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(_databaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new AppDbContext(options, Enumerable.Empty<ISaveChangesInterceptor>());
        _contexts.Add(context);
        return context;
    }

    private CartService NewService(AppDbContext? context = null)
    {
        var inventoryMock = new Mock<IInventoryService>();
        inventoryMock
            .Setup(i => i.GetAvailableAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(100m);

        return new CartService(
            new UnitOfWork(context ?? NewContext()),
            NullLogger<CartService>.Instance,
            inventoryMock.Object,
            Mock.Of<IOrderService>(),
            _clock);
    }

    public void Dispose()
    {
        foreach (var context in _contexts)
            context.Dispose();
    }

    private async Task<(int UserId, int ListingId)> SeedBuyerCartAndListingAsync(decimal price = 100_000m)
    {
        var db = NewContext();
        var user = new User
        {
            FirstName = "Cart",
            LastName = "Tester",
            PhoneNumber = $"0912{Random.Shared.Next(1000000, 9999999)}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.User.Add(user);
        await db.SaveChangesAsync();

        var customer = new Customer { UserId = user.UserId };
        db.Customer.Add(customer);

        var seller = new Seller
        {
            UserId = user.UserId,
            StoreName = $"Shop-{Guid.NewGuid():N}"[..20],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        db.Seller.Add(seller);

        var category = new ProductCategory { CategoryName = $"Cat-{Guid.NewGuid():N}"[..20] };
        db.ProductCategory.Add(category);
        await db.SaveChangesAsync();

        var sub = new ProductSubcategory { CategoryId = category.CategoryId, SubcategoryName = $"Sub-{Guid.NewGuid():N}"[..20] };
        db.ProductSubcategory.Add(sub);
        await db.SaveChangesAsync();

        var product = new Product { Name = $"Prod-{Guid.NewGuid():N}"[..20], SubcategoryId = sub.SubcategoryId, Unit = UnitOfMeasurement.Piece, IsActive = true };
        db.Product.Add(product);
        await db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        db.ProductVariant.Add(variant);
        await db.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = price,
            Status = SellerProductStatus.Active
        };
        db.SellerProduct.Add(listing);
        await db.SaveChangesAsync();

        return (user.UserId, listing.ListingId);
    }

    [Fact]
    public async Task QuoteAsync_TimeTravelWithFakeTimeProvider_EnforcesStartsAtAndExpiresAt()
    {
        var (userId, listingId) = await SeedBuyerCartAndListingAsync();
        var db = NewContext();
        var startsAt = _clock.GetUtcNow().UtcDateTime.AddDays(1);
        var expiresAt = _clock.GetUtcNow().UtcDateTime.AddDays(3);

        var coupon = new Coupon
        {
            Code = "TIMETRAVEL",
            DiscountType = CouponDiscountType.Percentage,
            DiscountPercentage = 10m,
            StartsAtUtc = startsAt,
            ExpiresAtUtc = expiresAt,
            IsActive = true
        };
        db.Coupon.Add(coupon);
        await db.SaveChangesAsync();

        var service = NewService(db);
        await service.AddItemAsync(userId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });

        var beforeStart = () => service.QuoteAsync(userId, null, new CartQuoteRequest { CouponCode = coupon.Code });
        (await beforeStart.Should().ThrowAsync<UnprocessableEntityException>()).Which.Code.Should().Be("COUPON_NOT_STARTED");

        _clock.Advance(TimeSpan.FromDays(1));
        var atStart = await service.QuoteAsync(userId, null, new CartQuoteRequest { CouponCode = coupon.Code });
        atStart.DiscountAmount.Should().Be(10_000m);

        _clock.Advance(TimeSpan.FromDays(2));
        var atExactExpiry = await service.QuoteAsync(userId, null, new CartQuoteRequest { CouponCode = coupon.Code });
        atExactExpiry.DiscountAmount.Should().Be(10_000m);

        _clock.Advance(TimeSpan.FromSeconds(1));
        var afterExpiry = () => service.QuoteAsync(userId, null, new CartQuoteRequest { CouponCode = coupon.Code });
        (await afterExpiry.Should().ThrowAsync<UnprocessableEntityException>()).Which.Code.Should().Be("COUPON_EXPIRED");
    }

    [Fact]
    public async Task AddItemAsync_StampsAddedAtFromInjectedTimeProvider()
    {
        var (userId, listingId) = await SeedBuyerCartAndListingAsync();
        var expectedAddedAt = new DateTimeOffset(2031, 3, 15, 8, 9, 10, TimeSpan.Zero);
        _clock.SetUtcNow(expectedAddedAt);

        var db = NewContext();
        var service = NewService(db);
        await service.AddItemAsync(userId, null, new AddCartItemDto { ListingId = listingId, Quantity = 2 });

        var item = await db.CartItem.AsNoTracking().SingleAsync();
        item.AddedAt.Should().Be(expectedAddedAt.UtcDateTime);
    }
}
