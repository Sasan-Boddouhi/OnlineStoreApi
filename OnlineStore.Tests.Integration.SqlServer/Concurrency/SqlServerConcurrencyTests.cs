using Application.Common.Constants;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Interfaces.Security;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.SqlServer.Infrastructure;
using OnlineStore.Tests.Shared.SqlServer;

namespace OnlineStore.Tests.Integration.SqlServer.Concurrency;

/// <summary>
/// Batch 88 (FP 25) — تست‌های هم‌زمانی واقعی روی SQL Server (Testcontainers) با <c>rowversion</c>،
/// ایندکس‌های یکتا و تراکنش‌های هم‌زمان واقعی.
/// </summary>
[Trait("Category", "SqlServer")]
public sealed class SqlServerConcurrencyTests : IClassFixture<SqlServerContainerFixture>
{
    private readonly SqlServerContainerFixture _server;

    public SqlServerConcurrencyTests(SqlServerContainerFixture server) => _server = server;

    [Fact]
    public async Task TwoConcurrentCheckouts_ForLastUnit_OnlyOneSucceeds()
    {
        await using var factory = new SqlServerConcurrencyFactory(_server.MasterConnectionString);
        await factory.InitializeDatabaseAsync();

        var (listingId, buyer1, buyer2) = await SeedCatalogAndTwoBuyersAsync(factory, initialStock: 1m);

        // Both buyers put the last unit in their carts before racing checkout.
        await AddCartItemAsync(factory, buyer1, listingId, 1m);
        await AddCartItemAsync(factory, buyer2, listingId, 1m);

        using var barrier = new Barrier(2);

        async Task<(bool Succeeded, Exception? Error)> RunCheckoutAsync(int buyerUserId)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var _ = factory.CurrentUser.Use(buyerUserId, "Customer");
            var checkout = scope.ServiceProvider.GetRequiredService<ICheckoutService>();

            barrier.SignalAndWait();
            try
            {
                await checkout.CheckoutAsync(buyerUserId, null, new CheckoutDto
                {
                    ShippingFullName = $"Buyer {buyerUserId}",
                    ShippingAddress = "Tehran",
                    ShippingPhoneNumber = "09120000001"
                });
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex);
            }
        }

        var results = await Task.WhenAll(
            Task.Run(() => RunCheckoutAsync(buyer1)),
            Task.Run(() => RunCheckoutAsync(buyer2)));

        results.Count(r => r.Succeeded).Should().Be(1, "only one checkout may claim the last unit");
        results.Count(r => !r.Succeeded && r.Error is ConflictException).Should().Be(1);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Order.CountAsync()).Should().Be(1);
        var inv = await db.Inventory.AsNoTracking().SingleAsync(i => i.ListingId == listingId);
        inv.Quantity.Should().Be(0m, "the single available unit must be consumed by the winning checkout");
    }

    [Fact]
    public async Task TwoConcurrentCheckouts_ForCouponAtLimit_OnlyOneClaimsCoupon()
    {
        await using var factory = new SqlServerConcurrencyFactory(_server.MasterConnectionString);
        await factory.InitializeDatabaseAsync();

        var (listingId, buyer1, buyer2) = await SeedCatalogAndTwoBuyersAsync(factory, initialStock: 10m);
        var couponCode = $"LAST-{Guid.NewGuid():N}"[..16];

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Coupon.Add(new Coupon
            {
                Code = couponCode,
                DiscountType = CouponDiscountType.Percentage,
                DiscountPercentage = 10m,
                UsageLimit = 1,
                UsedCount = 0,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        await AddCartItemAsync(factory, buyer1, listingId, 1m);
        await AddCartItemAsync(factory, buyer2, listingId, 1m);

        using var barrier = new Barrier(2);

        async Task<(bool Succeeded, Exception? Error)> RunCheckoutWithCouponAsync(int buyerUserId)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var _ = factory.CurrentUser.Use(buyerUserId, "Customer");
            var checkout = scope.ServiceProvider.GetRequiredService<ICheckoutService>();

            barrier.SignalAndWait();
            try
            {
                await checkout.CheckoutAsync(buyerUserId, null, new CheckoutDto
                {
                    ShippingFullName = $"Buyer {buyerUserId}",
                    ShippingAddress = "Tehran",
                    ShippingPhoneNumber = "09120000002",
                    CouponCode = couponCode
                });
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex);
            }
        }

        var results = await Task.WhenAll(
            Task.Run(() => RunCheckoutWithCouponAsync(buyer1)),
            Task.Run(() => RunCheckoutWithCouponAsync(buyer2)));

        results.Count(r => r.Succeeded).Should().Be(1, "a coupon with UsageLimit=1 may be redeemed by only one checkout");
        results.Count(r => !r.Succeeded && r.Error is AppException).Should().Be(1);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var coupon = await verifyDb.Coupon.AsNoTracking().SingleAsync(c => c.Code == couponCode);
        coupon.UsedCount.Should().Be(1);
    }

    [Fact]
    public async Task TwoConcurrentPayPayouts_OnlyOnePays_AndSingleLedgerEntryCreated()
    {
        await using var factory = new SqlServerConcurrencyFactory(_server.MasterConnectionString);
        await factory.InitializeDatabaseAsync();

        var (listingId, buyer1, _) = await SeedCatalogAndTwoBuyersAsync(factory, initialStock: 5m);
        var adminUserId = await GetAdminUserIdAsync(factory);

        var (orderId, _) = await CheckoutAndPayOrderAsync(factory, buyer1, listingId);

        // Ship & deliver the order to create a SellerPayout, then advance clock past hold period.
        int payoutId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            using var _ = factory.CurrentUser.Use(adminUserId, "Admin", PermissionCodes.AdminFull);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var group = await db.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderId == orderId);

            var dashboard = scope.ServiceProvider.GetRequiredService<ISellerDashboardService>();
            await dashboard.ShipSellerGroupAsync(orderId, group.OrderSellerGroupId, new BusinessLogic.DTOs.Dashboard.ShipSellerGroupRequest
            {
                CarrierName = "Post",
                TrackingNumber = "TRK-CONC-1"
            });
            await dashboard.DeliverSellerGroupAsync(orderId, group.OrderSellerGroupId);

            payoutId = await db.SellerPayout.AsNoTracking()
                .Where(p => p.OrderSellerGroupId == group.OrderSellerGroupId)
                .Select(p => p.SellerPayoutId)
                .SingleAsync();
        }

        factory.Clock.Advance(TimeSpan.FromDays(15));

        using var barrier = new Barrier(2);

        async Task<(bool Succeeded, Exception? Error)> RunPayPayoutAsync(string bankRef)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var _ = factory.CurrentUser.Use(adminUserId, "Admin", PermissionCodes.AdminFull);
            var payoutService = scope.ServiceProvider.GetRequiredService<ISellerPayoutService>();

            barrier.SignalAndWait();
            try
            {
                await payoutService.MarkAsPaidAsync(payoutId, bankRef);
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex);
            }
        }

        var results = await Task.WhenAll(
            Task.Run(() => RunPayPayoutAsync("BANK-REF-A")),
            Task.Run(() => RunPayPayoutAsync("BANK-REF-B")));

        results.Count(r => r.Succeeded).Should().Be(1, "double payout payment must be prevented by concurrency/state guard");
        results.Count(r => !r.Succeeded && r.Error is ConflictException).Should().Be(1);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var payout = await verifyDb.SellerPayout.AsNoTracking().SingleAsync(p => p.SellerPayoutId == payoutId);
        payout.Status.Should().Be(PayoutStatus.Paid);

        var ledgerCount = await verifyDb.LedgerTransaction.AsNoTracking()
            .CountAsync(e => e.Kind == LedgerKinds.PayoutPaid && e.SellerPayoutId == payoutId);
        ledgerCount.Should().Be(1);
    }

    [Fact]
    public async Task VerifyPayment_RacingAbandonedSweeperAndReconciliation_NeverCancelsCapturedPayment()
    {
        await using var factory = new SqlServerConcurrencyFactory(_server.MasterConnectionString);
        await factory.InitializeDatabaseAsync();

        var (listingId, buyer1, _) = await SeedCatalogAndTwoBuyersAsync(factory, initialStock: 5m);
        var adminUserId = await GetAdminUserIdAsync(factory);

        await AddCartItemAsync(factory, buyer1, listingId, 1m);
        int orderId;
        int paymentId;
        string authority;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            using var _ = factory.CurrentUser.Use(buyer1, "Customer");
            var checkout = scope.ServiceProvider.GetRequiredService<ICheckoutService>();
            var order = await checkout.CheckoutAsync(buyer1, null, new CheckoutDto
            {
                ShippingFullName = "Race Buyer",
                ShippingAddress = "Tehran",
                ShippingPhoneNumber = "09120000003"
            });
            orderId = order.OrderId;

            var init = scope.ServiceProvider.GetRequiredService<IPaymentInitiationService>();
            var initiated = await init.InitiateAsync(orderId, $"race-key-{Guid.NewGuid():N}");
            paymentId = initiated.PaymentId;
            authority = initiated.Authority!;
        }

        // Advance clock past AbandonedAfterMinutes so sweeper and reconciliation both pick up this payment.
        factory.Clock.Advance(TimeSpan.FromMinutes(45));

        // Gateway confirms payment was paid & verified; small async yield widens the race window.
        factory.PaymentGateway.VerifyHandler = async (auth, _, ct) =>
        {
            await Task.Delay(50, ct);
            return PaymentVerificationResult.Verified($"REF-{auth}");
        };
        factory.PaymentGateway.InquireHandler = async (_, ct) =>
        {
            await Task.Delay(30, ct);
            return PaymentInquiryResult.PaidNotVerified("PAID");
        };

        using var barrier = new Barrier(3);

        async Task RunVerifyAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var _ = factory.CurrentUser.Use(buyer1, "Customer");
            var verifier = scope.ServiceProvider.GetRequiredService<IPaymentVerificationService>();
            barrier.SignalAndWait();
            try { await verifier.VerifyAsync(authority); }
            catch (ServiceUnavailableException) { }
            catch (ConflictException) { }
        }

        async Task RunSweeperAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var sweeper = scope.ServiceProvider.GetRequiredService<IAbandonedPaymentSweeper>();
            barrier.SignalAndWait();
            await sweeper.SweepAsync();
        }

        async Task RunReconcileAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var _ = factory.CurrentUser.Use(adminUserId, "Admin", PermissionCodes.AdminFull);
            var verifier = scope.ServiceProvider.GetRequiredService<IPaymentVerificationService>();
            barrier.SignalAndWait();
            try { await verifier.ReconcileStalePaymentAsync(paymentId, askGateway: true, abandonedAfterMinutes: 30); }
            catch (ServiceUnavailableException) { }
            catch (ConflictException) { }
        }

        await Task.WhenAll(
            Task.Run(RunVerifyAsync),
            Task.Run(RunSweeperAsync),
            Task.Run(RunReconcileAsync));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var payment = await verifyDb.Payment.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId);
        payment.State.Should().Be(PaymentState.Succeeded, "a captured payment must never be cancelled by a racing sweeper or reconciler");

        var orderRow = await verifyDb.Order.AsNoTracking().SingleAsync(o => o.OrderId == orderId);
        orderRow.Status.Should().Be(OrderStatus.Processing);
        orderRow.PaidAtUtc.Should().NotBeNull();

        var captureLedgerCount = await verifyDb.LedgerTransaction.AsNoTracking()
            .CountAsync(e => e.Kind == LedgerKinds.PaymentCaptured && e.PaymentId == paymentId);
        captureLedgerCount.Should().Be(1);
    }

    [Fact]
    public async Task TwoConcurrentConfirmRefunds_OnlyOneSucceeds_AndSingleRefundLedgerEntryCreated()
    {
        await using var factory = new SqlServerConcurrencyFactory(_server.MasterConnectionString);
        await factory.InitializeDatabaseAsync();

        var (listingId, buyer1, _) = await SeedCatalogAndTwoBuyersAsync(factory, initialStock: 5m);
        var adminUserId = await GetAdminUserIdAsync(factory);

        var (_, paymentId) = await CheckoutAndPayOrderAsync(factory, buyer1, listingId);

        // Move payment Succeeded -> RefundPending.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            using var _ = factory.CurrentUser.Use(adminUserId, "Admin", PermissionCodes.AdminFull);
            var refunds = scope.ServiceProvider.GetRequiredService<IRefundService>();
            await refunds.RefundPaymentAsync(paymentId, "customer requested cancellation");
        }

        using var barrier = new Barrier(2);

        async Task<(bool Succeeded, Exception? Error)> RunConfirmRefundAsync(string bankRef)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            using var _ = factory.CurrentUser.Use(adminUserId, "Admin", PermissionCodes.AdminFull);
            var refunds = scope.ServiceProvider.GetRequiredService<IRefundService>();

            barrier.SignalAndWait();
            try
            {
                await refunds.ConfirmRefundAsync(paymentId, new ConfirmRefundRequest
                {
                    BankReference = bankRef,
                    Note = "refund bank transfer"
                });
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex);
            }
        }

        var results = await Task.WhenAll(
            Task.Run(() => RunConfirmRefundAsync("REFUND-REF-1")),
            Task.Run(() => RunConfirmRefundAsync("REFUND-REF-2")));

        results.Count(r => r.Succeeded).Should().Be(1, "only one concurrent refund confirmation may succeed");
        results.Count(r => !r.Succeeded && r.Error is ConflictException).Should().Be(1);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var payment = await verifyDb.Payment.AsNoTracking().SingleAsync(p => p.PaymentId == paymentId);
        payment.State.Should().Be(PaymentState.Refunded);

        var refundLedgerCount = await verifyDb.LedgerTransaction.AsNoTracking()
            .CountAsync(e => e.Kind == LedgerKinds.RefundConfirmed && e.PaymentId == paymentId);
        refundLedgerCount.Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentRefreshTokenRotation_ProducesAtMostOneNewToken_AndKeepsSessionActiveInGraceWindow()
    {
        await using var factory = new SqlServerConcurrencyFactory(_server.MasterConnectionString);
        await factory.InitializeDatabaseAsync();

        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        const string password = "Passw0rd1";
        var deviceId = $"conc-dev-{Guid.NewGuid():N}";

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var customerRole = await db.Role.SingleAsync(r => r.Code == "Customer");

            var user = new User
            {
                FirstName = "Refresh",
                LastName = "Racer",
                PhoneNumber = phone,
                PasswordHash = hasher.Hash(password),
                SecurityStamp = Guid.NewGuid().ToString(),
                IsActive = true
            };
            db.User.Add(user);
            await db.SaveChangesAsync();

            db.UserRole.Add(new UserRole { UserId = user.UserId, RoleId = customerRole.RoleId });
            await db.SaveChangesAsync();
        }

        string initialRefreshToken;
        Guid sessionId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            var login = await auth.LoginAsync(
                new LoginDto { PhoneNumber = phone, Password = password, DeviceId = deviceId },
                new ClientRequestInfo("127.0.0.1", "SqlServerConcurrencyTest"));
            login.Should().NotBeNull();
            initialRefreshToken = login!.RefreshToken!;

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            sessionId = await db.UserSession.AsNoTracking()
                .Where(s => s.UserId == login.User.UserId)
                .Select(s => s.Id)
                .SingleAsync();
        }

        using var barrier = new Barrier(2);

        async Task<(AuthResultDto? Result, Exception? Error)> RunRefreshAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
            barrier.SignalAndWait();
            try
            {
                var res = await auth.RefreshTokenAsync(initialRefreshToken, deviceId);
                return (res, null);
            }
            catch (Exception ex)
            {
                return (null, ex);
            }
        }

        var results = await Task.WhenAll(
            Task.Run(RunRefreshAsync),
            Task.Run(RunRefreshAsync));

        results.Count(r => r.Result is not null).Should().Be(1, "exactly one concurrent refresh rotation should mint a new refresh token");

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await verifyDb.UserSession.AsNoTracking().SingleAsync(s => s.Id == sessionId);
        session.Status.Should().Be(UserSession.SessionStatus.Active,
            "a concurrent refresh race inside the grace window must not revoke the legitimate session");

        var activeTokens = await verifyDb.RefreshToken.AsNoTracking()
            .CountAsync(t => t.SessionId == sessionId && !t.IsRevoked);
        activeTokens.Should().Be(1);
    }

    // ==================== helpers ====================

    private static async Task<int> GetAdminUserIdAsync(SqlServerConcurrencyFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var existing = await db.User.AsNoTracking()
            .Where(u => u.UserRoles.Any(ur => ur.Role.Code == "Admin" || ur.Role.Code == "SuperAdmin"))
            .Select(u => u.UserId)
            .FirstOrDefaultAsync();
        if (existing > 0)
            return existing;

        var adminRole = await db.Role.SingleAsync(r => r.Code == "Admin");
        var admin = new User
        {
            FirstName = "Sql",
            LastName = "Admin",
            PhoneNumber = $"0910{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        db.User.Add(admin);
        await db.SaveChangesAsync();
        db.UserRole.Add(new UserRole { UserId = admin.UserId, RoleId = adminRole.RoleId });
        await db.SaveChangesAsync();
        return admin.UserId;
    }

    private static async Task<(int ListingId, int Buyer1UserId, int Buyer2UserId)> SeedCatalogAndTwoBuyersAsync(
        SqlServerConcurrencyFactory factory,
        decimal initialStock)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var category = new ProductCategory { CategoryName = $"Cat-{Guid.NewGuid():N}"[..20], IsActive = true };
        db.ProductCategory.Add(category);
        await db.SaveChangesAsync();

        var subcategory = new ProductSubcategory { SubcategoryName = $"Sub-{Guid.NewGuid():N}"[..20], CategoryId = category.CategoryId, IsActive = true };
        db.ProductSubcategory.Add(subcategory);
        await db.SaveChangesAsync();

        var sellerUser = new User
        {
            FirstName = "Conc",
            LastName = "Seller",
            PhoneNumber = $"0911{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        db.User.Add(sellerUser);
        await db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"ConcShop-{Guid.NewGuid():N}"[..24],
            Status = SellerStatus.Approved,
            IsActive = true,
            CommissionRate = 10m
        };
        db.Seller.Add(seller);

        var province = new Province { ProvinceName = $"P-{Guid.NewGuid():N}"[..20] };
        db.Province.Add(province);
        await db.SaveChangesAsync();

        db.SellerBankAccount.Add(new SellerBankAccount
        {
            SellerId = seller.SellerId,
            Sheba = "IR062960000000100324200001",
            HolderName = "Conc Seller",
            IsVerified = true,
            VerifiedAtUtc = factory.Clock.GetUtcNow().UtcDateTime
        });

        var city = new City { CityName = $"C-{Guid.NewGuid():N}"[..20], ProvinceId = province.ProvinceId };
        db.City.Add(city);
        await db.SaveChangesAsync();

        var address = new Address
        {
            CityId = city.CityId,
            StreetAddress = "Warehouse St",
            Plaque = "1",
            Unit = "1",
            PostalCode = "1234567890",
            RecipientFirstName = "Conc",
            RecipientLastName = "Seller",
            UserId = sellerUser.UserId
        };
        db.Address.Add(address);
        await db.SaveChangesAsync();

        var warehouse = new Warehouse { Name = $"W-{Guid.NewGuid():N}"[..20], SellerId = seller.SellerId, AddressId = address.AddressId };
        db.Warehouse.Add(warehouse);

        var product = new Product { Name = $"Prod-{Guid.NewGuid():N}"[..24], SubcategoryId = subcategory.SubcategoryId, Unit = UnitOfMeasurement.Piece, IsActive = true };
        db.Product.Add(product);
        await db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        db.ProductVariant.Add(variant);
        await db.SaveChangesAsync();

        var listing = new SellerProduct { SellerId = seller.SellerId, VariantId = variant.VariantId, Price = 200_000m, Status = SellerProductStatus.Active };
        db.SellerProduct.Add(listing);
        await db.SaveChangesAsync();

        db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, initialStock));

        var buyer1 = new User
        {
            FirstName = "Buyer",
            LastName = "One",
            PhoneNumber = $"0914{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        var buyer2 = new User
        {
            FirstName = "Buyer",
            LastName = "Two",
            PhoneNumber = $"0915{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        db.User.AddRange(buyer1, buyer2);
        await db.SaveChangesAsync();

        db.Customer.AddRange(new Customer { UserId = buyer1.UserId }, new Customer { UserId = buyer2.UserId });
        await db.SaveChangesAsync();

        return (listing.ListingId, buyer1.UserId, buyer2.UserId);
    }

    private static async Task AddCartItemAsync(SqlServerConcurrencyFactory factory, int buyerUserId, int listingId, decimal quantity)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        using var _ = factory.CurrentUser.Use(buyerUserId, "Customer");
        var cart = scope.ServiceProvider.GetRequiredService<ICartService>();
        await cart.AddItemAsync(buyerUserId, null, new AddCartItemDto { ListingId = listingId, Quantity = quantity });
    }

    private static async Task<(int OrderId, int PaymentId)> CheckoutAndPayOrderAsync(
        SqlServerConcurrencyFactory factory,
        int buyerUserId,
        int listingId)
    {
        await AddCartItemAsync(factory, buyerUserId, listingId, 1m);

        await using var scope = factory.Services.CreateAsyncScope();
        using var _ = factory.CurrentUser.Use(buyerUserId, "Customer");

        var checkout = scope.ServiceProvider.GetRequiredService<ICheckoutService>();
        var order = await checkout.CheckoutAsync(buyerUserId, null, new CheckoutDto
        {
            ShippingFullName = "Paid Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = "09120000009"
        });

        var init = scope.ServiceProvider.GetRequiredService<IPaymentInitiationService>();
        var initiated = await init.InitiateAsync(order.OrderId, $"pay-{Guid.NewGuid():N}");

        var verifier = scope.ServiceProvider.GetRequiredService<IPaymentVerificationService>();
        await verifier.VerifyAsync(initiated.Authority!);

        return (order.OrderId, initiated.PaymentId);
    }
}