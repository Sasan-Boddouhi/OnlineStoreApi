using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.OrderItem;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Contract;

/// <summary>
/// Batch 62 (PM-01): قرارداد سفارش — شمارهٔ یکتا، snapshot آدرس و زمان، گروه‌های فروشنده، پرداخت،
/// canCancel و مهلت مرجوعی ۷ روزه.
/// </summary>
public class Phase15Batch62OrderContractTests : ControllerIntegrationTestBase
{
    public Phase15Batch62OrderContractTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private AppDbContext Db => GetService<AppDbContext>();
    private IOrderService OrderService => GetService<IOrderService>();
    private IPaymentService PaymentService => GetService<IPaymentService>();

    [Fact]
    public async Task CreateOrder_WritesTheOrderNumberAndAddressSnapshot()
    {
        var (buyerUser, buyer) = await CreateUserAsync();

        var created = await OrderService.CreateEmptyOrderAsync(
            buyer.CustomerId,
            "B62 Buyer",
            "Tehran, Street 1",
            "09120000000",
            shippingProvince: "Tehran",
            shippingCity: "Tehran",
            shippingPostalCode: "1234567890",
            customerNote: "please call before delivery");

        created.OrderNumber.Should().MatchRegex("^OS[0-9]{8}$");
        created.ShippingProvince.Should().Be("Tehran");
        created.ShippingCity.Should().Be("Tehran");
        created.ShippingPostalCode.Should().Be("1234567890");
        created.CustomerNote.Should().Be("please call before delivery");
        created.PaidAtUtc.Should().BeNull();
        _ = buyerUser;
    }

    [Fact]
    public async Task PaidOrder_SetsPaidAtUtcAndDetailsExposeGroupsPaymentAndCanCancel()
    {
        var (orderId, buyerUserId) = await CreatePaidOrderAsync();

        SetCurrentUser(buyerUserId, "Customer");
        var details = await OrderService.GetOrderDetailsAsync(buyerUserId, orderId);

        details.Should().NotBeNull();
        details!.Groups.Should().ContainSingle();
        details.Groups[0].SellerName.Should().NotBeNullOrWhiteSpace();
        details.Groups[0].Items.Should().ContainSingle();
        details.Payment.Should().NotBeNull();
        details.Payment!.State.Should().Be(PaymentState.Succeeded);
        details.Payment.PaidAtUtc.Should().NotBeNull();
        details.PaidAtUtc.Should().NotBeNull("payment capture records the paid time on the order");
        details.CanCancel.Should().BeTrue("nothing has shipped yet");
        details.CanRequestReturn.Should().BeFalse();
        details.ReturnDeadlineUtc.Should().BeNull();
    }

    [Fact]
    public async Task ShippedOrder_CannotBeCancelled()
    {
        var (orderId, buyerUserId) = await CreatePaidOrderAsync();
        await SetGroupShippedAsync(orderId);

        SetCurrentUser(buyerUserId, "Customer");
        var details = await OrderService.GetOrderDetailsAsync(buyerUserId, orderId);

        details!.CanCancel.Should().BeFalse("the customer can only cancel before the first parcel ships");
    }

    [Fact]
    public async Task DeliveredOrder_CanRequestReturnOnlyInsideTheSevenDayWindow()
    {
        var (orderId, buyerUserId) = await CreatePaidOrderAsync();
        await SetGroupDeliveredAsync(orderId, DateTime.UtcNow);

        SetCurrentUser(buyerUserId, "Customer");
        var details = await OrderService.GetOrderDetailsAsync(buyerUserId, orderId);

        details!.CanRequestReturn.Should().BeTrue();
        details.ReturnDeadlineUtc.Should().NotBeNull();
        details.ReturnDeadlineUtc!.Value.Should().BeCloseTo(DateTime.UtcNow.AddDays(7), TimeSpan.FromMinutes(5));

        Db.ChangeTracker.Clear();
        var group = await Db.OrderSellerGroup.AsTracking().SingleAsync(g => g.OrderId == orderId);
        Db.Entry(group).Property(nameof(OrderSellerGroup.DeliveredAt)).CurrentValue = DateTime.UtcNow.AddDays(-8);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var late = await OrderService.GetOrderDetailsAsync(buyerUserId, orderId);
        late!.CanRequestReturn.Should().BeFalse("the 7-day window has passed");
        late.ReturnDeadlineUtc!.Value.Should().BeBefore(DateTime.UtcNow);
    }

    [Fact]
    public async Task CancelledOrder_SetsCancelledAtUtc()
    {
        var (orderId, buyerUserId, _) = await CreateUnpaidOrderAsync();

        SetCurrentUser(buyerUserId, "Customer");
        await OrderService.CancelOrderAsync(orderId);
        Db.ChangeTracker.Clear();

        var order = await Db.Order.AsNoTracking().SingleAsync(o => o.OrderId == orderId);
        order.Status.Should().Be(OrderStatus.Cancelled);
        order.CancelledAtUtc.Should().NotBeNull();
    }

    // ==================== helpers ====================

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    private async Task<(int OrderId, int BuyerUserId)> CreatePaidOrderAsync()
    {
        var (orderId, buyerUserId, _) = await CreateUnpaidOrderAsync();
        SetCurrentUser(buyerUserId, "Customer");
        var initiation = await PaymentService.InitiateAsync(orderId, null);
        (await PaymentService.VerifyAsync(initiation.Authority!)).State.Should().Be(PaymentState.Succeeded);
        Db.ChangeTracker.Clear();
        return (orderId, buyerUserId);
    }

    private async Task SetGroupShippedAsync(int orderId)
    {
        var group = await Db.OrderSellerGroup.AsTracking().SingleAsync(g => g.OrderId == orderId);
        group.MarkShipped("Post", "TRACK-B62", DateTime.UtcNow);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    private async Task SetGroupDeliveredAsync(int orderId, DateTime deliveredAt)
    {
        var group = await Db.OrderSellerGroup.AsTracking().SingleAsync(g => g.OrderId == orderId);
        if (group.Status != SellerGroupStatus.Shipped)
            group.MarkShipped("Post", "TRACK-B62", deliveredAt.AddDays(-1));
        group.MarkDelivered(deliveredAt);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    private async Task<(int OrderId, int BuyerUserId, int CustomerId)> CreateUnpaidOrderAsync()
    {
        var (sellerUser, _) = await CreateUserAsync();
        var listingId = await CreateSellerWithListingAsync(sellerUser.UserId);

        var (buyerUser, buyer) = await CreateUserAsync();
        SetCurrentUser(buyerUser.UserId, "Customer");

        var order = await OrderService.CreateEmptyOrderAsync(
            buyer.CustomerId, "B62 Buyer", "Tehran", "09120000000");
        await OrderService.AddItemToOrderAsync(
            order.OrderId, new AddOrderItemDto { ListingId = listingId, Quantity = 1 });
        Db.ChangeTracker.Clear();

        return (order.OrderId, buyerUser.UserId, buyer.CustomerId);
    }

    private async Task<(User User, Customer Customer)> CreateUserAsync()
    {
        var user = new User
        {
            FirstName = "B62",
            LastName = "User",
            PhoneNumber = $"09{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        Db.User.Add(user);
        await Db.SaveChangesAsync();

        var customer = new Customer { UserId = user.UserId };
        Db.Customer.Add(customer);
        await Db.SaveChangesAsync();

        return (user, customer);
    }

    private async Task<int> CreateSellerWithListingAsync(int sellerUserId)
    {
        var seller = new Seller
        {
            UserId = sellerUserId,
            StoreName = $"B62Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        Db.Seller.Add(seller);

        var product = new Product
        {
            Name = $"B62-{Guid.NewGuid():N}"[..30],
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
            Price = 150_000m,
            Status = SellerProductStatus.Active
        };
        Db.SellerProduct.Add(listing);
        await Db.SaveChangesAsync();

        var warehouse = await Db.Warehouse.FirstAsync(w => w.SellerId == null);
        Db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, 10m));
        await Db.SaveChangesAsync();

        return listing.ListingId;
    }
}