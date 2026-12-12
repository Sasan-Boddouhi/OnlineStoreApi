using Application.Entities;
using Application.Exceptions;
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
/// Batch 65 — نمای خودِ فروشنده: سفارش‌ها، بدهی‌ها و صورت‌حساب با مالکیت از هویت درخواست،
/// به‌همراه نرخ کمیسیون در SellerDto.
/// </summary>
public class Phase15Batch65SellerMeTests : BaseIntegrationTest
{
    public Phase15Batch65SellerMeTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private AppDbContext Db => GetService<AppDbContext>();
    private IOrderService OrderService => GetService<IOrderService>();
    private IPaymentService PaymentService => GetService<IPaymentService>();
    private ISellerPayoutService PayoutService => GetService<ISellerPayoutService>();
    private ISellerMeService SellerMe => GetService<ISellerMeService>();
    private ISellerService SellerService => GetService<ISellerService>();

    [Fact]
    public async Task SellerDto_ExposesTheCommissionRate()
    {
        var (sellerUser, seller) = await CreateSellerAsync(commissionRate: 12.5m);
        SetCurrentUser(sellerUser.UserId, "Seller");

        var dto = await SellerService.GetByUserIdAsync(sellerUser.UserId);

        dto.Should().NotBeNull();
        dto!.CommissionRate.Should().Be(12.5m);
    }

    [Fact]
    public async Task Orders_ReturnOnlyTheCurrentSellersParcels_WithFilters()
    {
        var (sellerAUser, sellerA) = await CreateSellerAsync(commissionRate: 10m);
        var (sellerBUser, sellerB) = await CreateSellerAsync(commissionRate: 10m);

        var orderA = await CreateOrderAsync(sellerA.SellerId, sellerAUser.UserId, price: 100_000m);
        var orderB = await CreateOrderAsync(sellerB.SellerId, sellerBUser.UserId, price: 50_000m);

        SetCurrentUser(sellerAUser.UserId, "Seller");

        var all = await SellerMe.GetOrdersAsync(null, null, null, null);
        all.TotalCount.Should().Be(1);
        all.Items.Should().ContainSingle();
        all.Items[0].OrderId.Should().Be(orderA.OrderId);
        all.Items[0].OrderNumber.Should().Be(orderA.OrderNumber);
        all.Items[0].ItemCount.Should().Be(1);
        all.Items[0].SubTotal.Should().Be(100_000m);
        all.Items[0].OrderStatus.Should().Be(OrderStatus.Pending);

        var byNumber = await SellerMe.GetOrdersAsync(null, null, null, orderB.OrderNumber);
        byNumber.TotalCount.Should().Be(0, "another seller's order is never visible");

        var byNumberA = await SellerMe.GetOrdersAsync(null, null, null, orderA.OrderNumber);
        byNumberA.TotalCount.Should().Be(1);

        var byStatus = await SellerMe.GetOrdersAsync(OrderStatus.Processing, null, null, null);
        byStatus.TotalCount.Should().Be(0);

        var future = await SellerMe.GetOrdersAsync(null, DateTime.UtcNow.AddDays(1), null, null);
        future.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task Debts_ReturnOnlyTheCurrentSellers_AndFilterBySettled()
    {
        var (sellerAUser, sellerA) = await CreateSellerAsync(commissionRate: 10m);
        var (_, sellerB) = await CreateSellerAsync(commissionRate: 10m);

        Db.SellerDebt.Add(new SellerDebt
        {
            SellerId = sellerA.SellerId,
            OriginalAmount = 10_000m,
            Reason = "open debt",
            CreatedAtUtc = DateTime.UtcNow
        });
        Db.SellerDebt.Add(new SellerDebt
        {
            SellerId = sellerA.SellerId,
            OriginalAmount = 5_000m,
            Reason = "settled debt",
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1)
        });
        Db.SellerDebt.Add(new SellerDebt
        {
            SellerId = sellerB.SellerId,
            OriginalAmount = 99_000m,
            Reason = "another seller",
            CreatedAtUtc = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var settledDebt = await Db.SellerDebt.SingleAsync(d => d.SellerId == sellerA.SellerId && d.Reason == "settled debt");
        settledDebt.ApplySettlement(5_000m, DateTime.UtcNow);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        SetCurrentUser(sellerAUser.UserId, "Seller");

        var open = await SellerMe.GetDebtsAsync(settled: false);
        open.TotalCount.Should().Be(1);
        open.Items[0].Reason.Should().Be("open debt");
        open.Items[0].RemainingAmount.Should().Be(10_000m);

        var settled = await SellerMe.GetDebtsAsync(settled: true);
        settled.TotalCount.Should().Be(1);
        settled.Items[0].Reason.Should().Be("settled debt");
        settled.Items[0].IsSettled.Should().BeTrue();

        var all = await SellerMe.GetDebtsAsync(settled: null);
        all.TotalCount.Should().Be(2, "only the current seller's debts are visible");
    }

    [Fact]
    public async Task Statement_TotalsDeliveredSalesPaidPayoutsAndDebts()
    {
        var (sellerUser, seller) = await CreateSellerAsync(commissionRate: 10m);
        var order = await CreateOrderAsync(seller.SellerId, sellerUser.UserId, price: 100_000m, quantity: 1m);

        await PayAndDeliverAsync(order.OrderId, sellerUser.UserId);
        SetCurrentUser(sellerUser.UserId, "Seller");

        Db.ChangeTracker.Clear();
        var payout = await Db.SellerPayout.AsTracking().SingleAsync(p => p.OrderSellerGroupId == order.GroupId);
        Factory.Clock.Advance(TimeSpan.FromDays(8));
        await PayoutService.MarkAsPaidAsync(payout.SellerPayoutId, "B65-REF");

        Db.ChangeTracker.Clear();
        Db.SellerDebt.Add(new SellerDebt
        {
            SellerId = seller.SellerId,
            OriginalAmount = 10_000m,
            Reason = "return clawback",
            CreatedAtUtc = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var statement = await SellerMe.GetStatementAsync(null, null);

        statement.SellerId.Should().Be(seller.SellerId);
        statement.GrossSales.Should().Be(100_000m);
        statement.Commission.Should().Be(10_000m);
        statement.SellerEarnings.Should().Be(90_000m);
        statement.DeliveredOrders.Should().Be(1);
        statement.PayoutsPaid.Should().Be(90_000m);
        statement.PaidPayouts.Should().Be(1);
        statement.PendingPayouts.Should().Be(0m);
        statement.DebtsCreated.Should().Be(10_000m);
        statement.OpenDebt.Should().Be(10_000m);
    }

    [Fact]
    public async Task Statement_IncludesPayoutsWithHoldDateNetAndDebtOffset()
    {
        var (sellerUser, seller) = await CreateSellerAsync(commissionRate: 10m);
        var order = await CreateOrderAsync(seller.SellerId, sellerUser.UserId, price: 100_000m);
        await PayAndDeliverAsync(order.OrderId, sellerUser.UserId);

        Db.ChangeTracker.Clear();
        Db.SellerDebt.Add(new SellerDebt
        {
            SellerId = seller.SellerId,
            OriginalAmount = 5_000m,
            Reason = "open clawback",
            CreatedAtUtc = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        SetCurrentUser(sellerUser.UserId, "Seller");

        var statement = await SellerMe.GetStatementAsync(null, null);

        statement.Payouts.Should().ContainSingle();
        var payout = statement.Payouts[0];
        payout.Status.Should().Be(PayoutStatus.Pending);
        payout.AvailableAtUtc.Should().BeAfter(DateTime.UtcNow, "the statement must expose the payout hold date");
        payout.Amount.Should().Be(90_000m);
        payout.DebtOffsetAmount.Should().Be(5_000m);
        payout.NetAmount.Should().Be(85_000m);

        statement.PendingPayouts.Should().Be(90_000m);
        statement.PendingPayoutsNet.Should().Be(85_000m);
        statement.PendingPayoutDebtOffset.Should().Be(5_000m);
    }

    [Fact]
    public async Task NonSeller_IsForbidden()
    {
        var (buyer, _) = await CreateCustomerAsync();
        SetCurrentUser(buyer.UserId, "Customer");

        var act = () => SellerMe.GetOrdersAsync(null, null, null, null);

        var ex = await act.Should().ThrowAsync<ForbiddenException>();
        ex.And.Code.Should().Be("NOT_A_SELLER");
    }

    // ==================== helpers ====================

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    private async Task<(User User, Customer Customer)> CreateCustomerAsync()
    {
        var user = new User
        {
            FirstName = "B65",
            LastName = "User",
            PhoneNumber = $"0919{Random.Shared.Next(1000000, 9999999):D7}",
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

    private async Task<(User User, Seller Seller)> CreateSellerAsync(decimal commissionRate)
    {
        var (user, _) = await CreateCustomerAsync();
        var seller = new Seller
        {
            UserId = user.UserId,
            StoreName = $"B65Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true,
            CommissionRate = commissionRate
        };
        Db.Seller.Add(seller);
        await Db.SaveChangesAsync();

        // Payouts may only be paid to a verified bank account (Batch 50).
        Db.SellerBankAccount.Add(new SellerBankAccount
        {
            SellerId = seller.SellerId,
            Sheba = "IR" + new string('0', 24),
            HolderName = "B65 Seller",
            IsVerified = true,
            VerifiedAtUtc = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        return (user, seller);
    }

    private async Task<(int OrderId, string OrderNumber, int GroupId)> CreateOrderAsync(
        int sellerId,
        int sellerUserId,
        decimal price,
        decimal quantity = 1m)
    {
        var listingId = await CreateListingAsync(sellerId, price);
        var (buyer, customer) = await CreateCustomerAsync();
        SetCurrentUser(buyer.UserId, "Customer");

        var order = await OrderService.CreateEmptyOrderAsync(
            customer.CustomerId, "B65 Buyer", "Tehran", "09120000000");
        await OrderService.AddItemToOrderAsync(order.OrderId, new AddOrderItemDto
        {
            ListingId = listingId,
            Quantity = quantity
        });

        Db.ChangeTracker.Clear();
        var group = await Db.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderId == order.OrderId);
        _ = sellerUserId;
        return (order.OrderId, order.OrderNumber, group.OrderSellerGroupId);
    }

    private async Task<int> CreateListingAsync(int sellerId, decimal price)
    {
        var product = new Product
        {
            Name = $"B65-{Guid.NewGuid():N}"[..30],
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
            SellerId = sellerId,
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

    private async Task PayAndDeliverAsync(int orderId, int sellerUserId)
    {
        // پرداخت با هویت خریدار انجام می‌شود؛ سپس ارسال/تحویل با هویت فروشنده.
        var buyerUserId = await Db.Order
            .Where(o => o.OrderId == orderId)
            .Select(o => o.Customer.UserId)
            .SingleAsync();
        SetCurrentUser(buyerUserId, "Customer");

        var initiation = await PaymentService.InitiateAsync(orderId, null);
        await PaymentService.VerifyAsync(initiation.Authority!);

        SetCurrentUser(sellerUserId, "Seller");
        Db.ChangeTracker.Clear();
        var group = await Db.OrderSellerGroup.AsTracking().SingleAsync(g => g.OrderId == orderId);
        group.MarkShipped("Post", $"TRK-{Guid.NewGuid():N}"[..12], DateTime.UtcNow);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        await OrderService.MarkDeliveredAsync(orderId);
        Db.ChangeTracker.Clear();
    }
}