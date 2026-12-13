using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Dashboard;
using BusinessLogic.DTOs.Finance;
using BusinessLogic.DTOs.Payout;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Services;

/// <summary>
/// Batch 51 (FIN-07) — دفتر مالی: هر رویداد پولی یک سند متوازن می‌سازد؛ جریان کامل (پرداخت → تحویل → تسویه)
/// موجودی‌ها را درست جابه‌جا می‌کند و جریان برگشت وجه به صفر می‌رسد.
/// </summary>
public class Phase15Batch51LedgerTests : ControllerIntegrationTestBase
{
    private const decimal InitialStock = 10m;

    private IOrderService OrderService => GetService<IOrderService>();
    private ICartService CartService => GetService<ICartService>();
    private ICheckoutService CheckoutService => GetService<ICheckoutService>();
    private IPaymentService PaymentService => GetService<IPaymentService>();
    private ISellerDashboardService DashboardService => GetService<ISellerDashboardService>();
    private ISellerPayoutService PayoutService => GetService<ISellerPayoutService>();
    private ILedgerService LedgerService => GetService<ILedgerService>();
    private AppDbContext DbContext => GetService<AppDbContext>();
    private DateTime ClockNow => Factory.Clock.GetUtcNow().UtcDateTime;

    public Phase15Batch51LedgerTests(IntegrationTestFactory<Program> factory) : base(factory)
    {
        Factory.Clock.SetUtcNow(DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task FullFlow_PayDeliverPayout_MovesSellerPayableToBank_AndTheLedgerBalances()
    {
        var seeded = await CreateOrderAsync(100_000m);
        await PayAllAsync(seeded);
        await ShipAndDeliverAllAsync(seeded);

        var payout = await SinglePayoutAsync(seeded);
        Factory.Clock.Advance(TimeSpan.FromDays(8));
        SetCurrentUser(1, "Admin");
        var paid = await PayoutService.MarkAsPaidAsync(payout.SellerPayoutId, "BANK-LEDGER");

        DbContext.ChangeTracker.Clear();
        var trial = await LedgerService.GetTrialBalanceAsync();
        trial.TotalDebit.Should().Be(trial.TotalCredit, "هر سند متوازن است، پس جمع کل هم باید برابر باشد");

        var group = await DbContext.OrderSellerGroup.AsNoTracking()
            .SingleAsync(g => g.OrderId == seeded.OrderId);
        var balances = trial.Rows.GroupBy(r => r.Account).ToDictionary(g => g.Key, g => g.Sum(r => r.Balance));
        decimal Balance(string account) => balances.TryGetValue(account, out var value) ? value : 0m;

        Balance(LedgerAccounts.SellerPayable).Should().Be(0m);
        Balance(LedgerAccounts.SellerPayableAvailable).Should().Be(0m, "پس از پرداخت تسویه، سهم فروشنده صفر می‌شود");
        Balance(LedgerAccounts.PlatformCommission).Should().Be(-group.CommissionAmount,
            "کمیسیون به‌صورت بستانکار (منفی در بدهکار−بستانکار) می‌ماند");
        Balance(LedgerAccounts.GatewayClearing).Should().Be(seeded.OrderTotal);
        Balance(LedgerAccounts.Bank).Should().Be(-payout.Amount, "خالص تسویه از بانک خارج شده است");
        (Balance(LedgerAccounts.GatewayClearing) + Balance(LedgerAccounts.Bank))
            .Should().Be(group.CommissionAmount, "پول دریافت‌شده منهای پول پرداخت‌شده = کمیسیون پلتفرم");

        var kinds = await DbContext.LedgerTransaction.AsNoTracking()
            .Where(t => t.OrderId == seeded.OrderId)
            .Select(t => t.Kind)
            .ToListAsync();
        kinds.Should().Contain(new[]
        {
            LedgerKinds.PaymentCaptured,
            LedgerKinds.SellerGroupDelivered,
            LedgerKinds.PayoutPaid
        });
        paid.DestinationSheba.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task RefundFlow_RequestAndConfirm_LeavesEveryNonCashAccountAtZero()
    {
        var seeded = await CreateOrderAsync(100_000m);
        await PayAllAsync(seeded);

        // برگشت وجه کامل توسط ادمین: درخواست (RefundPending) و سپس تأیید واریز بانکی.
        SetCurrentUser(1, "Admin");
        var payment = await DbContext.Payment.AsNoTracking()
            .SingleAsync(p => p.OrderId == seeded.OrderId && p.State == PaymentState.Succeeded);
        await PaymentService.RefundPaymentAsync(payment.PaymentId, "مشتری انصراف داد");
        await PaymentService.ConfirmRefundAsync(payment.PaymentId, new BusinessLogic.DTOs.Payment.ConfirmRefundRequest
        {
            BankReference = "BANK-REF-LEDGER",
            Note = "واریز شد"
        });

        DbContext.ChangeTracker.Clear();
        var trial = await LedgerService.GetTrialBalanceAsync();
        trial.TotalDebit.Should().Be(trial.TotalCredit);

        var balances = trial.Rows.GroupBy(r => r.Account).ToDictionary(g => g.Key, g => g.Sum(r => r.Balance));
        decimal Balance(string account) => balances.TryGetValue(account, out var value) ? value : 0m;

        Balance(LedgerAccounts.SellerPayable).Should().Be(0m);
        Balance(LedgerAccounts.SellerPayableAvailable).Should().Be(0m);
        Balance(LedgerAccounts.PlatformCommission).Should().Be(0m);
        Balance(LedgerAccounts.PlatformCouponExpense).Should().Be(0m);
        Balance(LedgerAccounts.CustomerRefundPayable).Should().Be(0m);
        Balance(LedgerAccounts.GatewayClearing).Should().Be(seeded.OrderTotal);
        Balance(LedgerAccounts.Bank).Should().Be(-seeded.OrderTotal);
        (Balance(LedgerAccounts.GatewayClearing) + Balance(LedgerAccounts.Bank))
            .Should().Be(0m, "برگشت کامل وجه، اثر پول را صفر می‌کند");

        var kinds = await DbContext.LedgerTransaction.AsNoTracking()
            .Where(t => t.OrderId == seeded.OrderId)
            .Select(t => t.Kind)
            .ToListAsync();
        kinds.Should().Contain(new[]
        {
            LedgerKinds.PaymentCaptured,
            LedgerKinds.RefundRequested,
            LedgerKinds.RefundConfirmed
        });
    }

    [Fact]
    public async Task LedgerAndTrialBalanceEndpoints_AreAdminOnly_AndFilterByOrder()
    {
        var seeded = await CreateOrderAsync(50_000m);
        await PayAllAsync(seeded);

        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var ledgerResponse = await Client.GetAsync($"/api/v1/finance/ledger?orderId={seeded.OrderId}&pageSize=10");
        ledgerResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var ledger = await ledgerResponse.Content.ReadFromJsonAsync<PagedResult<LedgerTransactionDto>>(TestJson.Options);
        ledger!.Items.Should().NotBeEmpty();
        ledger.Items.Should().OnlyContain(t => t.OrderId == seeded.OrderId);
        ledger.Items.SelectMany(t => t.Lines).Should().NotBeEmpty();

        var trialResponse = await Client.GetAsync("/api/v1/finance/trial-balance");
        trialResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var trial = await trialResponse.Content.ReadFromJsonAsync<TrialBalanceDto>(TestJson.Options);
        trial!.TotalDebit.Should().Be(trial.TotalCredit);

        var (customerToken, _) = await CreateCustomerAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.GetAsync("/api/v1/finance/ledger")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ==================== helpers ====================

    private sealed record SeededOrder(int OrderId, decimal OrderTotal, int BuyerUserId, int SellerUserId, int SellerId, int GroupId);

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    private async Task<SeededOrder> CreateOrderAsync(decimal price)
    {
        var seller = await CreateSellerAsync();
        var listingId = await CreateListingAsync(seller, price);
        var buyer = await CreateUserAsync();

        SetCurrentUser(buyer.UserId, "Customer");
        await CartService.AddItemAsync(buyer.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });
        var order = await CheckoutService.CheckoutAsync(buyer.UserId, null, new CheckoutDto
        {
            ShippingFullName = "B51 Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = "09120000000"
        });

        DbContext.ChangeTracker.Clear();
        var group = await DbContext.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderId == order.OrderId);

        return new SeededOrder(order.OrderId, order.TotalAmount, buyer.UserId, seller.UserId, seller.SellerId, group.OrderSellerGroupId);
    }

    private async Task PayAllAsync(SeededOrder seeded)
    {
        SetCurrentUser(seeded.BuyerUserId, "Customer");
        var initiation = await PaymentService.InitiateAsync(seeded.OrderId, null);
        (await PaymentService.VerifyAsync(initiation.Authority!)).State.Should().Be(PaymentState.Succeeded);
        DbContext.ChangeTracker.Clear();
    }

    private async Task ShipAndDeliverAllAsync(SeededOrder seeded)
    {
        SetCurrentUser(seeded.SellerUserId, "Seller");
        await DashboardService.ShipSellerGroupAsync(
            seeded.OrderId, seeded.GroupId,
            new ShipSellerGroupRequest { CarrierName = "Tipax", TrackingNumber = $"TPX-{Guid.NewGuid():N}"[..20] });
        await DashboardService.DeliverSellerGroupAsync(seeded.OrderId, seeded.GroupId);
        DbContext.ChangeTracker.Clear();
    }

    private Task<SellerPayout> SinglePayoutAsync(SeededOrder seeded)
        => DbContext.SellerPayout.AsNoTracking().SingleAsync(p => p.OrderSellerGroupId == seeded.GroupId);

    private async Task<(string Token, int UserId)> CreateCustomerAsync()
    {
        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var response = await Client.PostRegisterWithVerifiedPhoneAsync(Factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = "B51",
            LastName = "Customer",
            DeviceId = $"device-{Guid.NewGuid():N}",
            DateOfBirth = "1370/01/01"
        });
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<BusinessLogic.DTOs.Auth.AuthResultDto>(TestJson.Options);
        var user = await DbContext.User.AsNoTracking().SingleAsync(u => u.PhoneNumber == phone);
        return (auth!.AccessToken, user.UserId);
    }

    private async Task<User> CreateUserAsync()
    {
        var user = new User
        {
            FirstName = "B51",
            LastName = "User",
            PhoneNumber = $"09{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        DbContext.User.Add(user);
        await DbContext.SaveChangesAsync();
        DbContext.Customer.Add(new Customer { UserId = user.UserId });
        await DbContext.SaveChangesAsync();
        return user;
    }

    private async Task<Seller> CreateSellerAsync()
    {
        var user = await CreateUserAsync();
        var seller = new Seller
        {
            UserId = user.UserId,
            StoreName = $"B51Shop-{Guid.NewGuid():N}",
            Status = SellerStatus.Approved,
            IsActive = true
        };
        DbContext.Seller.Add(seller);
        await DbContext.SaveChangesAsync();

        DbContext.SellerBankAccount.Add(new SellerBankAccount
        {
            SellerId = seller.SellerId,
            Sheba = "IR820540102680020817909002",
            HolderName = seller.StoreName,
            IsVerified = true
        });
        await DbContext.SaveChangesAsync();
        return seller;
    }

    private async Task<int> CreateListingAsync(Seller seller, decimal price)
    {
        var product = new Product
        {
            Name = $"B51-{Guid.NewGuid():N}",
            
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        DbContext.Product.Add(product);
        await DbContext.SaveChangesAsync();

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

        var province = new Province { ProvinceName = $"P-{Guid.NewGuid():N}" };
        DbContext.Province.Add(province);
        await DbContext.SaveChangesAsync();

        var city = new City { CityName = $"C-{Guid.NewGuid():N}", ProvinceId = province.ProvinceId };
        DbContext.City.Add(city);
        await DbContext.SaveChangesAsync();

        var address = new Address
        {
            CityId = city.CityId,
            StreetAddress = "Warehouse St",
            Plaque = "1",
            Unit = "1",
            PostalCode = "1234567890",
            RecipientFirstName = "B51",
            RecipientLastName = "Shop",
            UserId = seller.UserId
        };
        DbContext.Address.Add(address);
        await DbContext.SaveChangesAsync();

        var warehouse = new Warehouse { Name = $"W-{Guid.NewGuid():N}", SellerId = seller.SellerId, AddressId = address.AddressId };
        DbContext.Warehouse.Add(warehouse);
        await DbContext.SaveChangesAsync();

        DbContext.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, InitialStock));
        await DbContext.SaveChangesAsync();
        DbContext.ChangeTracker.Clear();

        return listing.ListingId;
    }
}
