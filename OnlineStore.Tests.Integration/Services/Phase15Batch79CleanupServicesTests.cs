using Application.Entities;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Online_Store_Application.Services;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Services;

public class Phase15Batch79CleanupServicesTests : BaseIntegrationTest
{
    private AppDbContext Db => GetService<AppDbContext>();

    public Phase15Batch79CleanupServicesTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GuestCartCleanup_RealDatabase_RespectsLastItemChange()
    {
        var now = Factory.Clock.GetUtcNow().UtcDateTime;

        var user = new User
        {
            FirstName = "Cart",
            LastName = "Owner",
            PhoneNumber = "09120007901",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        Db.User.Add(user);
        await Db.SaveChangesAsync();

        var product = new Product { Name = "Cleanup Test Item", SubcategoryId = 1 };
        Db.Product.Add(product);
        await Db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "V", Sku = $"SKU-{Guid.NewGuid():N}" };
        Db.ProductVariant.Add(variant);
        await Db.SaveChangesAsync();

        var seller = new Seller { UserId = user.UserId, StoreName = $"Store-{Guid.NewGuid():N}", Status = SellerStatus.Approved };
        Db.Seller.Add(seller);
        await Db.SaveChangesAsync();

        var listing = new SellerProduct { SellerId = seller.SellerId, VariantId = variant.VariantId, Price = 10_000m, Status = SellerProductStatus.Active };
        Db.SellerProduct.Add(listing);
        await Db.SaveChangesAsync();

        var staleCart = new Cart { UserId = null, SessionId = $"sess-{Guid.NewGuid():N}" };
        var activeCart = new Cart { UserId = null, SessionId = $"sess-{Guid.NewGuid():N}" };
        var userCart = new Cart { UserId = user.UserId, SessionId = null };
        Db.Cart.AddRange(staleCart, activeCart, userCart);
        await Db.SaveChangesAsync();

        var staleItem = new CartItem { CartId = staleCart.CartId, ListingId = listing.ListingId, VariantId = variant.VariantId, Quantity = 1, UnitPrice = 10_000m, AddedAt = now.AddDays(-10) };
        var freshItem = new CartItem { CartId = activeCart.CartId, ListingId = listing.ListingId, VariantId = variant.VariantId, Quantity = 1, UnitPrice = 10_000m, AddedAt = now.AddDays(-1) };
        Db.CartItem.AddRange(staleItem, freshItem);
        await Db.SaveChangesAsync();

        // Backdate Cart.ModifiedOn on all carts via ExecuteUpdate (bypasses AuditInterceptor),
        // and backdate only staleItem's ModifiedOn so activeCart stays alive solely via its item change.
        var oldTimestamp = now.AddDays(-10);
        await Db.Cart
            .Where(c => c.CartId == staleCart.CartId || c.CartId == activeCart.CartId || c.CartId == userCart.CartId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ModifiedOn, oldTimestamp));
        await Db.CartItem
            .Where(i => i.CartItemId == staleItem.CartItemId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ModifiedOn, oldTimestamp));
        Db.ChangeTracker.Clear();

        using var hosted = new CartCleanupService(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<CartCleanupService>.Instance,
            Factory.Clock);

        var deletedCount = await hosted.RunCleanupAsync();

        deletedCount.Should().Be(1);
        (await Db.Cart.AnyAsync(c => c.CartId == staleCart.CartId)).Should().BeFalse();
        (await Db.Cart.AnyAsync(c => c.CartId == activeCart.CartId)).Should().BeTrue("guest cart has an item added within 7 days");
        (await Db.Cart.AnyAsync(c => c.CartId == userCart.CartId)).Should().BeTrue("registered user carts are preserved");
    }

    [Fact]
    public async Task TokenSessionCleanup_RealDatabase_PurgesUnrevokedExpiredTokensAndStaleSessions()
    {
        var now = Factory.Clock.GetUtcNow().UtcDateTime;

        var user = new User
        {
            FirstName = "Session",
            LastName = "User",
            PhoneNumber = "09120007902",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        Db.User.Add(user);
        await Db.SaveChangesAsync();

        var revokedSession = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.UserId,
            DeviceId = "dev-revoked",
            CreatedAtUtc = now.AddDays(-40),
            LastActivityUtc = now.AddDays(-35),
            AbsoluteExpiryUtc = now.AddDays(-10),
            Status = UserSession.SessionStatus.Revoked,
            RevokedAtUtc = now.AddDays(-31)
        };
        var idleExpiredSession = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.UserId,
            DeviceId = "dev-idle",
            CreatedAtUtc = now.AddDays(-50),
            LastActivityUtc = now.AddDays(-45),
            AbsoluteExpiryUtc = now.AddDays(5),
            Status = UserSession.SessionStatus.Active
        };
        var activeSession = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.UserId,
            DeviceId = "dev-active",
            CreatedAtUtc = now.AddDays(-3),
            LastActivityUtc = now.AddDays(-1),
            AbsoluteExpiryUtc = now.AddDays(25),
            Status = UserSession.SessionStatus.Active
        };
        Db.UserSession.AddRange(revokedSession, idleExpiredSession, activeSession);
        await Db.SaveChangesAsync();

        // Chained self-referential tokens inside revokedSession + unrevoked expired token + live token.
        var newerRevokedToken = new RefreshTokenEntity
        {
            TokenIdentifier = $"t-{Guid.NewGuid():N}",
            SessionId = revokedSession.Id,
            UserId = user.UserId,
            CreatedAt = now.AddDays(-35),
            ExpiryDate = now.AddDays(-25),
            IsRevoked = true,
            RevokedAtUtc = now.AddDays(-31)
        };
        Db.RefreshToken.Add(newerRevokedToken);
        await Db.SaveChangesAsync();

        var olderRevokedToken = new RefreshTokenEntity
        {
            TokenIdentifier = $"t-{Guid.NewGuid():N}",
            SessionId = revokedSession.Id,
            UserId = user.UserId,
            CreatedAt = now.AddDays(-40),
            ExpiryDate = now.AddDays(-32),
            IsRevoked = true,
            RevokedAtUtc = now.AddDays(-35),
            ReplacedByTokenId = newerRevokedToken.Id
        };
        var unrevokedExpiredToken = new RefreshTokenEntity
        {
            TokenIdentifier = $"t-{Guid.NewGuid():N}",
            SessionId = activeSession.Id,
            UserId = user.UserId,
            CreatedAt = now.AddDays(-40),
            ExpiryDate = now.AddDays(-31),
            IsRevoked = false
        };
        var activeToken = new RefreshTokenEntity
        {
            TokenIdentifier = $"t-{Guid.NewGuid():N}",
            SessionId = activeSession.Id,
            UserId = user.UserId,
            CreatedAt = now.AddDays(-1),
            ExpiryDate = now.AddDays(6),
            IsRevoked = false
        };
        Db.RefreshToken.AddRange(olderRevokedToken, unrevokedExpiredToken, activeToken);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        using var hosted = new ExpiredTokenCleanupService(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExpiredTokenCleanupService>.Instance,
            Factory.Clock);

        var purgedCount = await hosted.RunCleanupAsync();

        // 3 stale tokens purged + 2 stale sessions purged.
        purgedCount.Should().Be(5);
        (await Db.UserSession.AnyAsync(s => s.Id == revokedSession.Id)).Should().BeFalse();
        (await Db.UserSession.AnyAsync(s => s.Id == idleExpiredSession.Id)).Should().BeFalse();
        (await Db.UserSession.AnyAsync(s => s.Id == activeSession.Id)).Should().BeTrue();
        (await Db.RefreshToken.AnyAsync(t => t.Id == unrevokedExpiredToken.Id)).Should().BeFalse();
        (await Db.RefreshToken.AnyAsync(t => t.Id == activeToken.Id)).Should().BeTrue();
    }
}
