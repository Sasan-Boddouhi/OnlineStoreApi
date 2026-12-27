using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Dashboard;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Services;

/// <summary>
/// Batch 92 (FP 38) — تست یکپارچهٔ صف خروجی اعلان‌ها (Transactional Outbox):
/// درج هم‌تراکنش پیام برای پرداخت سفارش، ارسال بسته، تأیید برگشت وجه و واریز تسویه،
/// و ارسال پیامک‌ها از راه <see cref="IOutboxDispatcher"/> و <see cref="ISmsSender"/>.
/// </summary>
public class Phase15Batch92NotificationOutboxTests : BaseIntegrationTest
{
    public Phase15Batch92NotificationOutboxTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private AppDbContext Db => GetService<AppDbContext>();
    private ICartService CartService => GetService<ICartService>();
    private ICheckoutService CheckoutService => GetService<ICheckoutService>();
    private IPaymentInitiationService PaymentInit => GetService<IPaymentInitiationService>();
    private IPaymentVerificationService PaymentVerify => GetService<IPaymentVerificationService>();
    private IRefundService RefundService => GetService<IRefundService>();
    private ISellerDashboardService SellerDashboard => GetService<ISellerDashboardService>();
    private ISellerPayoutService PayoutService => GetService<ISellerPayoutService>();
    private IOutboxDispatcher Dispatcher => GetService<IOutboxDispatcher>();

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    [Fact]
    public async Task OrderPaid_Shipped_AndPayoutPaid_EnqueueOutboxMessages_AndDispatchSms()
    {
        var (listingId, buyerUser, sellerUser, seller) = await SeedOrderScenarioAsync();

        // 1) Checkout + Pay -> Order.Paid outbox row created in the same transaction.
        SetCurrentUser(buyerUser.UserId, "Customer");
        await CartService.AddItemAsync(buyerUser.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });
        var order = await CheckoutService.CheckoutAsync(buyerUser.UserId, null, new CheckoutDto
        {
            ShippingFullName = "Outbox Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = buyerUser.PhoneNumber
        });

        var init = await PaymentInit.InitiateAsync(order.OrderId, $"b92-pay-{Guid.NewGuid():N}");
        await PaymentVerify.VerifyAsync(init.Authority!);

        var paidMsg = await Db.OutboxMessage.AsNoTracking()
            .SingleAsync(m => m.EventType == OutboxEventTypes.OrderPaid);
        paidMsg.Status.Should().Be(OutboxMessageStatus.Pending);
        paidMsg.RecipientPhone.Should().Be(buyerUser.PhoneNumber);
        Factory.Sms.Messages.Should().BeEmpty("SMS must only be sent by the outbox dispatcher, not inline");

        (await Dispatcher.DispatchBatchAsync()).Should().Be(1);
        Factory.Sms.Messages.Should().ContainSingle(m =>
            m.PhoneNumber == buyerUser.PhoneNumber && m.Text.Contains(order.OrderNumber));
        (await Db.OutboxMessage.AsNoTracking().SingleAsync(m => m.OutboxMessageId == paidMsg.OutboxMessageId))
            .Status.Should().Be(OutboxMessageStatus.Sent);

        // 2) Ship seller group -> Order.Shipped outbox row created in the same transaction.
        var group = await Db.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderId == order.OrderId);
        SetCurrentUser(sellerUser.UserId, "Seller");
        await SellerDashboard.ShipSellerGroupAsync(order.OrderId, group.OrderSellerGroupId, new ShipSellerGroupRequest
        {
            CarrierName = "Tipax",
            TrackingNumber = "TRK-B92-123"
        });

        var shippedMsg = await Db.OutboxMessage.AsNoTracking()
            .SingleAsync(m => m.EventType == OutboxEventTypes.OrderShipped);
        shippedMsg.Status.Should().Be(OutboxMessageStatus.Pending);
        shippedMsg.RecipientPhone.Should().Be(buyerUser.PhoneNumber);

        (await Dispatcher.DispatchBatchAsync()).Should().Be(1);
        Factory.Sms.Messages.Should().Contain(m =>
            m.PhoneNumber == buyerUser.PhoneNumber && m.Text.Contains("TRK-B92-123") && m.Text.Contains("Tipax"));

        // 3) Deliver + advance past hold + pay payout -> Payout.Paid outbox row sent to seller phone.
        await SellerDashboard.DeliverSellerGroupAsync(order.OrderId, group.OrderSellerGroupId);
        var payoutId = await Db.SellerPayout.AsNoTracking()
            .Where(p => p.OrderSellerGroupId == group.OrderSellerGroupId)
            .Select(p => p.SellerPayoutId)
            .SingleAsync();

        Factory.Clock.Advance(TimeSpan.FromDays(15));
        SetCurrentUser(1, "Admin");
        await PayoutService.MarkAsPaidAsync(payoutId, "PAY-REF-92");

        var payoutMsg = await Db.OutboxMessage.AsNoTracking()
            .SingleAsync(m => m.EventType == OutboxEventTypes.PayoutPaid);
        payoutMsg.Status.Should().Be(OutboxMessageStatus.Pending);
        payoutMsg.RecipientPhone.Should().Be(sellerUser.PhoneNumber);

        (await Dispatcher.DispatchBatchAsync()).Should().Be(1);
        Factory.Sms.Messages.Should().Contain(m =>
            m.PhoneNumber == sellerUser.PhoneNumber && m.Text.Contains("PAY-REF-92"));

        // Second dispatch with no pending messages sends 0.
        (await Dispatcher.DispatchBatchAsync()).Should().Be(0);
    }

    [Fact]
    public async Task PaymentRefundConfirmed_EnqueuesOutboxMessageOnlyOnConfirm_AndDispatchesSms()
    {
        var (listingId, buyerUser, _, _) = await SeedOrderScenarioAsync();

        SetCurrentUser(buyerUser.UserId, "Customer");
        await CartService.AddItemAsync(buyerUser.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });
        var order = await CheckoutService.CheckoutAsync(buyerUser.UserId, null, new CheckoutDto
        {
            ShippingFullName = "Refund Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = buyerUser.PhoneNumber
        });

        var init = await PaymentInit.InitiateAsync(order.OrderId, $"b92-ref-{Guid.NewGuid():N}");
        await PaymentVerify.VerifyAsync(init.Authority!);

        // Drain the Order.Paid message first.
        (await Dispatcher.DispatchBatchAsync()).Should().Be(1);

        // Request refund (not confirmed yet) -> must NOT enqueue Refund.Confirmed.
        SetCurrentUser(1, "Admin");
        await RefundService.RefundPaymentAsync(init.PaymentId, "buyer cancelled");
        (await Db.OutboxMessage.AsNoTracking().AnyAsync(m => m.EventType == OutboxEventTypes.RefundConfirmed))
            .Should().BeFalse("refund SMS must only be queued once the bank transfer is confirmed");

        // Confirm refund -> Refund.Confirmed outbox row is written in the same transaction.
        await RefundService.ConfirmRefundAsync(init.PaymentId, new ConfirmRefundRequest
        {
            BankReference = "REFUND-BNK-92",
            Note = "transferred"
        });

        var refundMsg = await Db.OutboxMessage.AsNoTracking()
            .SingleAsync(m => m.EventType == OutboxEventTypes.RefundConfirmed);
        refundMsg.Status.Should().Be(OutboxMessageStatus.Pending);
        refundMsg.RecipientPhone.Should().Be(buyerUser.PhoneNumber);

        (await Dispatcher.DispatchBatchAsync()).Should().Be(1);
        Factory.Sms.Messages.Should().Contain(m =>
            m.PhoneNumber == buyerUser.PhoneNumber && m.Text.Contains("REFUND-BNK-92"));
    }

    private async Task<(int ListingId, User BuyerUser, User SellerUser, Seller Seller)> SeedOrderScenarioAsync()
    {
        var sellerUser = new User
        {
            FirstName = "B92",
            LastName = "Seller",
            PhoneNumber = $"0912{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        var buyerUser = new User
        {
            FirstName = "B92",
            LastName = "Buyer",
            PhoneNumber = $"0913{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        Db.User.AddRange(sellerUser, buyerUser);
        await Db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B92Shop-{Guid.NewGuid():N}"[..24],
            Status = SellerStatus.Approved,
            IsActive = true,
            CommissionRate = 10m
        };
        Db.Seller.Add(seller);
        Db.Customer.Add(new Customer { UserId = buyerUser.UserId });
        await Db.SaveChangesAsync();

        Db.SellerBankAccount.Add(new SellerBankAccount
        {
            SellerId = seller.SellerId,
            HolderName = "B92 Seller",
            Sheba = "IR820540102680020817909002",
            IsVerified = true,
            VerifiedAtUtc = Factory.Clock.GetUtcNow().UtcDateTime
        });

        var province = new Province { ProvinceName = $"P92-{Guid.NewGuid():N}"[..20] };
        Db.Province.Add(province);
        await Db.SaveChangesAsync();
        var city = new City { CityName = $"C92-{Guid.NewGuid():N}"[..20], ProvinceId = province.ProvinceId };
        Db.City.Add(city);
        await Db.SaveChangesAsync();
        var address = new Address
        {
            CityId = city.CityId,
            StreetAddress = "Warehouse St",
            Plaque = "1",
            Unit = "1",
            PostalCode = "1234567890",
            RecipientFirstName = "B92",
            RecipientLastName = "Seller",
            UserId = sellerUser.UserId
        };
        Db.Address.Add(address);
        await Db.SaveChangesAsync();
        var warehouse = new Warehouse { Name = $"W92-{Guid.NewGuid():N}"[..20], SellerId = seller.SellerId, AddressId = address.AddressId };
        Db.Warehouse.Add(warehouse);

        var product = new Product { Name = $"Prod92-{Guid.NewGuid():N}"[..24], SubcategoryId = 1, Unit = UnitOfMeasurement.Piece, IsActive = true };
        Db.Product.Add(product);
        await Db.SaveChangesAsync();
        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        Db.ProductVariant.Add(variant);
        await Db.SaveChangesAsync();
        var listing = new SellerProduct { SellerId = seller.SellerId, VariantId = variant.VariantId, Price = 200_000m, Status = SellerProductStatus.Active };
        Db.SellerProduct.Add(listing);
        await Db.SaveChangesAsync();
        Db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, 10m));
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        return (listing.ListingId, buyerUser, sellerUser, seller);
    }
}