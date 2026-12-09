using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Services;

/// <summary>
/// Batch 66 — پرس‌وجوهای ادمین: فهرست پرداخت‌ها، دفتر حسابرسی، فیلترهای سفارش (تاریخ/تلفن/شماره) و مصرف کوپن.
/// </summary>
public class Phase15Batch66AdminQueryTests : BaseIntegrationTest
{
    public Phase15Batch66AdminQueryTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private AppDbContext Db => GetService<AppDbContext>();
    private IOrderService OrderService => GetService<IOrderService>();
    private IPaymentService PaymentService => GetService<IPaymentService>();
    private IAuditLogQueryService AuditLogs => GetService<IAuditLogQueryService>();
    private ICouponService CouponService => GetService<ICouponService>();

    [Fact]
    public async Task Payments_ListFiltersByStateGatewayOrderAndDate()
    {
        var buyer = await CreateCustomerAsync();
        var (paidOrder, _) = await CreateOrderAsync(buyer.CustomerId, buyer.UserId, price: 100_000m);
        var (pendingOrder, _) = await CreateOrderAsync(buyer.CustomerId, buyer.UserId, price: 50_000m);

        SetCurrentUser(buyer.UserId, "Customer");
        var completed = await PaymentService.InitiateAsync(paidOrder.OrderId, null);
        await PaymentService.VerifyAsync(completed.Authority!);
        await PaymentService.InitiateAsync(pendingOrder.OrderId, null);

        Db.ChangeTracker.Clear();

        var succeeded = await PaymentService.GetPaymentsAsync(
            PaymentState.Succeeded, null, null, null, null);
        succeeded.TotalCount.Should().Be(1);
        succeeded.Items[0].OrderId.Should().Be(paidOrder.OrderId);

        var pending = await PaymentService.GetPaymentsAsync(
            PaymentState.Pending, null, null, null, null);
        pending.TotalCount.Should().Be(1);
        pending.Items[0].OrderId.Should().Be(pendingOrder.OrderId);

        var byOrder = await PaymentService.GetPaymentsAsync(
            null, null, pendingOrder.OrderId, null, null);
        byOrder.TotalCount.Should().Be(1);
        byOrder.Items[0].OrderId.Should().Be(pendingOrder.OrderId);

        var inRange = await PaymentService.GetPaymentsAsync(
            null, null, null, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1));
        inRange.TotalCount.Should().Be(2);

        var future = await PaymentService.GetPaymentsAsync(
            null, null, null, DateTime.UtcNow.AddHours(1), null);
        future.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task AdminOrders_FilterByDatePhoneAndOrderNumber()
    {
        var buyer = await CreateCustomerAsync();
        var first = await CreateOrderAsync(buyer.CustomerId, buyer.UserId, price: 10_000m, phone: "09121111111");
        var second = await CreateOrderAsync(buyer.CustomerId, buyer.UserId, price: 20_000m, phone: "09122222222");

        Db.ChangeTracker.Clear();

        var byPhone = await OrderService.GetAdminOrdersAsync(
            null, 1, 20, phoneNumber: "+98 912 111 1111");
        byPhone.TotalCount.Should().Be(1);
        byPhone.Items[0].OrderId.Should().Be(first.order.OrderId);

        var byNumber = await OrderService.GetAdminOrdersAsync(
            null, 1, 20, orderNumber: second.order.OrderNumber);
        byNumber.TotalCount.Should().Be(1);
        byNumber.Items[0].OrderId.Should().Be(second.order.OrderId);

        var byDate = await OrderService.GetAdminOrdersAsync(
            null, 1, 20, fromUtc: DateTime.UtcNow.AddHours(-1), toUtc: DateTime.UtcNow.AddHours(1));
        byDate.TotalCount.Should().Be(2);

        var past = await OrderService.GetAdminOrdersAsync(
            null, 1, 20, toUtc: DateTime.UtcNow.AddHours(-1));
        past.TotalCount.Should().Be(0);

        var byStatus = await OrderService.GetAdminOrdersAsync(OrderStatus.Pending);
        byStatus.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task AuditLogs_FilterByUserActionEntityAndDate()
    {
        var now = DateTime.UtcNow;
        Db.AuditLog.AddRange(
            new AuditLog
            {
                OccurredOnUtc = now,
                UserId = 1,
                Action = "Order.Cancelled",
                EntityName = "Order",
                EntityId = "10",
                Details = "first"
            },
            new AuditLog
            {
                OccurredOnUtc = now.AddMinutes(-1),
                UserId = 2,
                Action = "Payment.Succeeded",
                EntityName = "Payment",
                EntityId = "20",
                Details = "second"
            },
            new AuditLog
            {
                OccurredOnUtc = now.AddDays(-3),
                UserId = 1,
                Action = "Order.Cancelled",
                EntityName = "Order",
                EntityId = "11",
                Details = "old"
            });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var byUser = await AuditLogs.GetAsync(1, null, null, null, null, null);
        byUser.TotalCount.Should().Be(2);

        var byAction = await AuditLogs.GetAsync(null, "Payment.Succeeded", null, null, null, null);
        byAction.TotalCount.Should().Be(1);
        byAction.Items[0].EntityId.Should().Be("20");

        var byEntity = await AuditLogs.GetAsync(null, null, "Order", "11", null, null);
        byEntity.TotalCount.Should().Be(1);
        byEntity.Items[0].Details.Should().Be("old");

        var recent = await AuditLogs.GetAsync(null, null, null, null, now.AddHours(-1), now.AddHours(1));
        recent.TotalCount.Should().Be(2);

        // Newest first.
        recent.Items[0].Details.Should().Be("first");
    }

    [Fact]
    public async Task CouponUsage_ListsTheOrdersThatUsedTheCoupon()
    {
        var coupon = new Coupon
        {
            Code = $"B66{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
            DiscountPercentage = 10m,
            IsActive = true
        };
        Db.Coupon.Add(coupon);
        await Db.SaveChangesAsync();

        var buyer = await CreateCustomerAsync();
        var (first, _) = await CreateOrderAsync(buyer.CustomerId, buyer.UserId, price: 100_000m);
        var (second, _) = await CreateOrderAsync(buyer.CustomerId, buyer.UserId, price: 50_000m);
        await CreateOrderAsync(buyer.CustomerId, buyer.UserId, price: 30_000m, couponId: null);

        Db.ChangeTracker.Clear();
        foreach (var orderId in new[] { first.OrderId, second.OrderId })
        {
            var order = await Db.Order.AsTracking().SingleAsync(o => o.OrderId == orderId);
            order.CouponId = coupon.CouponId;
            order.DiscountAmount = 10_000m;
        }
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var usage = await CouponService.GetUsageAsync(coupon.CouponId);

        usage.TotalCount.Should().Be(2);
        usage.Items.Select(u => u.OrderId).Should().BeEquivalentTo(new[] { first.OrderId, second.OrderId });
        usage.Items.Should().OnlyContain(u => u.DiscountAmount == 10_000m);

        var missing = () => CouponService.GetUsageAsync(999_999);
        await missing.Should().ThrowAsync<Application.Exceptions.NotFoundException>();
    }

    // ==================== helpers ====================

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    private async Task<(int UserId, int CustomerId)> CreateCustomerAsync()
    {
        var user = new User
        {
            FirstName = "B66",
            LastName = "User",
            PhoneNumber = $"0920{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        Db.User.Add(user);
        await Db.SaveChangesAsync();

        var customer = new Customer { UserId = user.UserId };
        Db.Customer.Add(customer);
        await Db.SaveChangesAsync();

        return (user.UserId, customer.CustomerId);
    }

    private async Task<((int OrderId, string OrderNumber) order, int ListingId)> CreateOrderAsync(
        int customerId,
        int buyerUserId,
        decimal price,
        string phone = "09120000000",
        int? couponId = null)
    {
        var listingId = await CreateListingAsync(price);
        SetCurrentUser(buyerUserId, "Customer");

        var order = await OrderService.CreateEmptyOrderAsync(
            customerId, "B66 Buyer", "Tehran", phone);
        await OrderService.AddItemToOrderAsync(order.OrderId, new AddOrderItemDto
        {
            ListingId = listingId,
            Quantity = 1
        });

        if (couponId.HasValue)
        {
            Db.ChangeTracker.Clear();
            var tracked = await Db.Order.AsTracking().SingleAsync(o => o.OrderId == order.OrderId);
            tracked.CouponId = couponId.Value;
            await Db.SaveChangesAsync();
        }

        Db.ChangeTracker.Clear();
        return ((order.OrderId, order.OrderNumber), listingId);
    }

    private async Task<int> CreateListingAsync(decimal price)
    {
        var sellerUser = new User
        {
            FirstName = "B66",
            LastName = "Seller",
            PhoneNumber = $"0921{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        Db.User.Add(sellerUser);
        await Db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B66Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        Db.Seller.Add(seller);

        var product = new Product
        {
            Name = $"B66-{Guid.NewGuid():N}"[..30],
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        Db.Product.Add(product);
        await Db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        Db.ProductVariant.Add(variant);
        await Db.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = price,
            Status = SellerProductStatus.Active
        };
        Db.SellerProduct.Add(listing);
        await Db.SaveChangesAsync();

        var warehouse = await Db.Warehouse.FirstAsync(w => w.SellerId == null);
        Db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, 10m));
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        return listing.ListingId;
    }
}