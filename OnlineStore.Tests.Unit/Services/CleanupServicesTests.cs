using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Online_Store_Application.Services;
using Xunit;

namespace OnlineStore.Tests.Unit.Services;

public class CleanupServicesTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(FixedNow);
    private readonly Mock<IUnitOfWork> _uowMock = new();

    [Fact]
    public async Task GuestCartCleaner_DeletesStaleGuestCarts_AndRespectsLastItemChange()
    {
        var cartRepoMock = new Mock<IGenericRepository<Cart>>();
        _uowMock.Setup(u => u.Repository<Cart>()).Returns(cartRepoMock.Object);

        Spec<Cart>? captured = null;
        var staleCarts = new List<Cart>
        {
            new() { CartId = 1, UserId = null, ModifiedOn = FixedNow.UtcDateTime.AddDays(-10) },
            new() { CartId = 2, UserId = null, ModifiedOn = FixedNow.UtcDateTime.AddDays(-8) }
        };

        cartRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<Cart>>(), It.IsAny<CancellationToken>()))
            .Callback<Spec<Cart>, CancellationToken>((spec, _) => captured = spec)
            .ReturnsAsync(staleCarts);
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var cleaner = new GuestCartCleaner(_uowMock.Object, _clock, Mock.Of<ILogger<GuestCartCleaner>>());
        var deletedCount = await cleaner.CleanAsync(CancellationToken.None);

        deletedCount.Should().Be(2);
        cartRepoMock.Verify(r => r.DeleteRange(staleCarts), Times.Once);
        _uowMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        var predicate = captured!.Criteria!.Compile();

        predicate(new Cart
        {
            CartId = 10,
            UserId = null,
            ModifiedOn = FixedNow.UtcDateTime.AddDays(-10),
            Items = new List<CartItem>
            {
                new()
                {
                    CartItemId = 1,
                    ModifiedOn = FixedNow.UtcDateTime.AddDays(-1),
                    AddedAt = FixedNow.UtcDateTime.AddDays(-10)
                }
            }
        }).Should().BeFalse("cart had an item modified within the last 7 days");

        predicate(new Cart
        {
            CartId = 11,
            UserId = null,
            ModifiedOn = FixedNow.UtcDateTime.AddDays(-10),
            Items = new List<CartItem>
            {
                new()
                {
                    CartItemId = 2,
                    ModifiedOn = FixedNow.UtcDateTime.AddDays(-10),
                    AddedAt = FixedNow.UtcDateTime.AddDays(-2)
                }
            }
        }).Should().BeFalse("cart had an item added within the last 7 days");

        predicate(new Cart
        {
            CartId = 12,
            UserId = null,
            ModifiedOn = FixedNow.UtcDateTime.AddDays(-10),
            Items = new List<CartItem>
            {
                new()
                {
                    CartItemId = 3,
                    ModifiedOn = FixedNow.UtcDateTime.AddDays(-9),
                    AddedAt = FixedNow.UtcDateTime.AddDays(-9)
                }
            }
        }).Should().BeTrue("all items are also older than 7 days");

        predicate(new Cart
        {
            CartId = 13,
            UserId = 42,
            ModifiedOn = FixedNow.UtcDateTime.AddDays(-30)
        }).Should().BeFalse("registered user carts are never deleted");
    }

    [Fact]
    public async Task TokenSessionCleaner_PurgesRevokedAndUnrevokedExpiredTokens_BreakingReplacementLinks()
    {
        var tokenRepoMock = new Mock<IGenericRepository<RefreshTokenEntity>>();
        _uowMock.Setup(u => u.Repository<RefreshTokenEntity>()).Returns(tokenRepoMock.Object);

        var staleTokens = new List<RefreshTokenEntity>
        {
            new() { Id = 1, IsRevoked = true, ExpiryDate = FixedNow.UtcDateTime.AddDays(-35), ReplacedByTokenId = 2 },
            new() { Id = 2, IsRevoked = false, ExpiryDate = FixedNow.UtcDateTime.AddDays(-31) }
        };

        var capturedSpecs = new List<Spec<RefreshTokenEntity>>();
        tokenRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
            .Callback<Spec<RefreshTokenEntity>, CancellationToken>((spec, _) => capturedSpecs.Add(spec))
            .ReturnsAsync(() => capturedSpecs.Count == 1 ? staleTokens : new List<RefreshTokenEntity>());
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var cleaner = CreateTokenSessionCleaner();
        var deletedCount = await cleaner.PurgeExpiredTokensAsync(CancellationToken.None);

        deletedCount.Should().Be(2);
        staleTokens[0].ReplacedByTokenId.Should().BeNull();
        tokenRepoMock.Verify(r => r.DeleteRange(staleTokens), Times.Once);
        _uowMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));

        var predicate = capturedSpecs[0].Criteria!.Compile();
        predicate(new RefreshTokenEntity
        {
            Id = 5,
            IsRevoked = false,
            ExpiryDate = FixedNow.UtcDateTime.AddDays(-35)
        }).Should().BeTrue("unrevoked expired tokens older than 30 days must also be purged");

        predicate(new RefreshTokenEntity
        {
            Id = 6,
            IsRevoked = false,
            ExpiryDate = FixedNow.UtcDateTime.AddDays(-5)
        }).Should().BeFalse("recently expired tokens inside the 30-day retention window stay");
    }

    [Fact]
    public async Task TokenSessionCleaner_PurgesExpiredAndRevokedSessions_AndPreservesActiveSessions()
    {
        var sessionRepoMock = new Mock<IGenericRepository<UserSession>>();
        var tokenRepoMock = new Mock<IGenericRepository<RefreshTokenEntity>>();
        _uowMock.Setup(u => u.Repository<UserSession>()).Returns(sessionRepoMock.Object);
        _uowMock.Setup(u => u.Repository<RefreshTokenEntity>()).Returns(tokenRepoMock.Object);

        var sessionId = Guid.NewGuid();
        var staleSessions = new List<UserSession>
        {
            new()
            {
                Id = sessionId,
                UserId = 1,
                DeviceId = "dev-1",
                Status = UserSession.SessionStatus.Revoked,
                RevokedAtUtc = FixedNow.UtcDateTime.AddDays(-31),
                LastActivityUtc = FixedNow.UtcDateTime.AddDays(-31),
                AbsoluteExpiryUtc = FixedNow.UtcDateTime.AddDays(5)
            }
        };

        var linkedToken = new RefreshTokenEntity { Id = 99, SessionId = sessionId, ReplacedByTokenId = 100 };

        Spec<UserSession>? capturedSpec = null;
        sessionRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<UserSession>>(), It.IsAny<CancellationToken>()))
            .Callback<Spec<UserSession>, CancellationToken>((spec, _) => capturedSpec = spec)
            .ReturnsAsync(staleSessions);
        tokenRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<RefreshTokenEntity> { linkedToken });
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var cleaner = CreateTokenSessionCleaner(idleTimeoutDays: 7);
        var purged = await cleaner.PurgeExpiredSessionsAsync(CancellationToken.None);

        purged.Should().Be(1);
        linkedToken.ReplacedByTokenId.Should().BeNull();
        sessionRepoMock.Verify(r => r.DeleteRange(staleSessions), Times.Once);

        var predicate = capturedSpec!.Criteria!.Compile();

        predicate(new UserSession
        {
            Id = Guid.NewGuid(),
            Status = UserSession.SessionStatus.Active,
            LastActivityUtc = FixedNow.UtcDateTime.AddDays(-38),
            AbsoluteExpiryUtc = FixedNow.UtcDateTime.AddDays(-1)
        }).Should().BeTrue("session has been idle beyond IdleTimeout (7d) + retention (30d)");

        predicate(new UserSession
        {
            Id = Guid.NewGuid(),
            Status = UserSession.SessionStatus.Active,
            LastActivityUtc = FixedNow.UtcDateTime.AddDays(-1),
            AbsoluteExpiryUtc = FixedNow.UtcDateTime.AddDays(-31)
        }).Should().BeTrue("session passed absolute expiry more than 30 days ago");

        predicate(new UserSession
        {
            Id = Guid.NewGuid(),
            Status = UserSession.SessionStatus.Active,
            LastActivityUtc = FixedNow.UtcDateTime.AddDays(-2),
            AbsoluteExpiryUtc = FixedNow.UtcDateTime.AddDays(20)
        }).Should().BeFalse("active recent session must not be purged");
    }

    [Fact]
    public async Task Batch46_TokenSessionCleaner_PurgesOtpCodesOlderThanTwoDays()
    {
        var otpRepoMock = new Mock<IGenericRepository<OtpCode>>();
        _uowMock.Setup(u => u.Repository<OtpCode>()).Returns(otpRepoMock.Object);

        var stale = new List<OtpCode>
        {
            new() { OtpCodeId = 1, PhoneNumber = "09120000001", CreatedAtUtc = FixedNow.UtcDateTime.AddDays(-3) }
        };

        Spec<OtpCode>? captured = null;
        otpRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<OtpCode>>(), It.IsAny<CancellationToken>()))
            .Callback<Spec<OtpCode>, CancellationToken>((spec, _) => captured = spec)
            .ReturnsAsync(stale);

        var cleaner = CreateTokenSessionCleaner();
        var deleted = await cleaner.PurgeExpiredOtpCodesAsync(CancellationToken.None);

        deleted.Should().Be(1);
        otpRepoMock.Verify(r => r.DeleteRange(stale), Times.Once);
        var predicate = captured!.Criteria!.Compile();
        predicate(new OtpCode { CreatedAtUtc = FixedNow.UtcDateTime.AddDays(-3) }).Should().BeTrue();
        predicate(new OtpCode { CreatedAtUtc = FixedNow.UtcDateTime.AddDays(-1) }).Should().BeFalse("still needed for the daily limit");
    }

    [Fact]
    public async Task HostedCleanupWrappers_DelegateToApplicationServices()
    {
        var orderSweeper = new Mock<IAbandonedOrderSweeper>();
        var cartCleaner = new Mock<IGuestCartCleaner>();
        var tokenCleaner = new Mock<ITokenSessionCleaner>();

        orderSweeper.Setup(s => s.SweepAsync(FixedNow.UtcDateTime, It.IsAny<CancellationToken>())).ReturnsAsync(3);
        cartCleaner.Setup(c => c.CleanAsync(It.IsAny<CancellationToken>())).ReturnsAsync(2);
        tokenCleaner.Setup(t => t.PurgeExpiredTokensAsync(It.IsAny<CancellationToken>())).ReturnsAsync(4);
        tokenCleaner.Setup(t => t.PurgeExpiredSessionsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(5);
        tokenCleaner.Setup(t => t.PurgeExpiredOtpCodesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(6);

        var services = new ServiceCollection();
        services.AddSingleton(orderSweeper.Object);
        services.AddSingleton(cartCleaner.Object);
        services.AddSingleton(tokenCleaner.Object);
        using var provider = services.BuildServiceProvider();
        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

        using var orderHosted = new AbandonedOrderCleanupService(
            scopeFactory, Mock.Of<ILogger<AbandonedOrderCleanupService>>(), _clock);
        using var cartHosted = new CartCleanupService(
            scopeFactory, Mock.Of<ILogger<CartCleanupService>>(), _clock);
        using var tokenHosted = new ExpiredTokenCleanupService(
            scopeFactory, Mock.Of<ILogger<ExpiredTokenCleanupService>>(), _clock);

        (await orderHosted.RunCleanupAsync(CancellationToken.None)).Should().Be(3);
        (await cartHosted.RunCleanupAsync(CancellationToken.None)).Should().Be(2);
        (await tokenHosted.RunCleanupAsync(CancellationToken.None)).Should().Be(9);
        (await tokenHosted.RunOtpCleanupAsync(CancellationToken.None)).Should().Be(6);

        orderSweeper.Verify(s => s.SweepAsync(FixedNow.UtcDateTime, It.IsAny<CancellationToken>()), Times.Once);
        cartCleaner.Verify(c => c.CleanAsync(It.IsAny<CancellationToken>()), Times.Once);
        tokenCleaner.Verify(t => t.PurgeExpiredTokensAsync(It.IsAny<CancellationToken>()), Times.Once);
        tokenCleaner.Verify(t => t.PurgeExpiredSessionsAsync(It.IsAny<CancellationToken>()), Times.Once);
        tokenCleaner.Verify(t => t.PurgeExpiredOtpCodesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    private TokenSessionCleaner CreateTokenSessionCleaner(int idleTimeoutDays = 7)
        => new(
            _uowMock.Object,
            _clock,
            Options.Create(new UserSessionOptions { IdleTimeoutDays = idleTimeoutDays }),
            Mock.Of<ILogger<TokenSessionCleaner>>());
}
