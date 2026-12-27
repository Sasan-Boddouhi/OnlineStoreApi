using Application.Entities;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Wallet;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 17 (Batch 105) — تست‌های یکپارچهٔ کیف پول مشتری و خط زمانی وضعیت سفارش.</summary>
public class Phase17Batch105WalletAndOrderTimelineTests : ControllerIntegrationTestBase
{
    public Phase17Batch105WalletAndOrderTimelineTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task Wallet_AdminAdjust_IsIdempotent_And_GuardsInsufficientBalance()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // Initial balance is 0
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var initial = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
        initial!.BalanceRial.Should().Be(0m);

        // Customer cannot adjust wallet
        var forbidResp = await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 100_000m }, TestJson.Options);
        forbidResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Admin credits 250,000 with DeduplicationKey
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var dedupKey = $"promo-b105-{suffix}";
        var tx1 = await (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust", new AdjustWalletRequest
        {
            AmountRial = 250_000m,
            IsCashback = true,
            Note = "هدیهٔ خوش‌آمد",
            DeduplicationKey = dedupKey
        }, TestJson.Options)).Content.ReadFromJsonAsync<WalletTransactionDto>(TestJson.Options);

        tx1!.Type.Should().Be(WalletTransactionType.Cashback);
        tx1.BalanceAfterRial.Should().Be(250_000m);

        // Idempotent replay with same DeduplicationKey does NOT double-credit
        var tx2 = await (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust", new AdjustWalletRequest
        {
            AmountRial = 250_000m,
            IsCashback = true,
            DeduplicationKey = dedupKey
        }, TestJson.Options)).Content.ReadFromJsonAsync<WalletTransactionDto>(TestJson.Options);
        tx2!.WalletTransactionId.Should().Be(tx1.WalletTransactionId);

        // Debit more than balance -> 409 INSUFFICIENT_WALLET_BALANCE
        var overDebit = await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust", new AdjustWalletRequest
        {
            AmountRial = -300_000m,
            Note = "کسر غیرمجاز"
        }, TestJson.Options);
        overDebit.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await overDebit.Content.ReadAsStringAsync()).Should().Contain("INSUFFICIENT_WALLET_BALANCE");

        // Admin inspects wallet
        var summary = await Client.GetFromJsonAsync<WalletSummaryDto>($"/api/v1/admin/wallets/{userId}", TestJson.Options);
        summary!.BalanceRial.Should().Be(250_000m);
        summary.Transactions.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task PartialWalletCheckout_ChargesGatewayRemainder_And_CancelRefundsWalletWithTimeline()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var (otherCustomerToken, _) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"کفش رانینگ {suffix}", 300_000m, stock: 10m);

        // Credit 100,000 Rial
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 100_000m, Note = "شارژ اولیه" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Customer adds 1 item (300,000) and requests quote with UseWalletBalance=true
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);

        var quote = await (await Client.PostAsJsonAsync("/api/v1/carts/quote",
            new CartQuoteRequest { UseWalletBalance = true }, TestJson.Options))
            .Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options);

        quote!.PayableTotal.Should().Be(300_000m);
        quote.WalletBalanceRial.Should().Be(100_000m);
        quote.WalletDeductionRial.Should().Be(100_000m);
        quote.GatewayPayableRial.Should().Be(200_000m);

        // Checkout with UseWalletBalance=true -> Order stays Pending, GatewayPayableAmount = 200,000
        var orderResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری کیف پول",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001051",
            UseWalletBalance = true
        }, TestJson.Options);
        orderResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var order = (await orderResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
        order.Status.Should().Be(OrderStatus.Pending);
        order.WalletAmountUsed.Should().Be(100_000m);
        order.GatewayPayableAmount.Should().Be(200_000m);

        // Wallet balance dropped to 0
        var afterCheckoutWallet = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
        afterCheckoutWallet!.BalanceRial.Should().Be(0m);

        // Initiate payment charges ONLY 200,000 (not 300,000!)
        var initResp = await Client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest { OrderId = order.OrderId }, TestJson.Options);
        initResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var init = (await initResp.Content.ReadFromJsonAsync<InitiatePaymentResultDto>(TestJson.Options))!;
        init.Amount.Should().Be(200_000m);

        // Cross-tenant timeline isolation: other customer gets 404
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherCustomerToken);
        (await Client.GetAsync($"/api/v1/orders/{order.OrderId}/timeline")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner cancels order -> 100,000 automatically refunded to wallet & timeline shows Pending -> Cancelled
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var refundedWallet = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
        refundedWallet!.BalanceRial.Should().Be(100_000m);
        refundedWallet.Transactions.Items.Should().Contain(t => t.Type == WalletTransactionType.OrderCancelRefund && t.AmountRial == 100_000m);

        var timeline = await Client.GetFromJsonAsync<List<OrderStatusHistoryDto>>($"/api/v1/orders/{order.OrderId}/timeline", TestJson.Options);
        timeline!.Select(h => h.ToStatus).Should().Equal(OrderStatus.Pending, OrderStatus.Cancelled);
    }

    [Fact]
    public async Task FullWalletCheckout_AutoConfirmsOrder_And_BlocksDuplicateGatewayPayment()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"تی‌شرت ورزشی {suffix}", 200_000m, stock: 10m);

        // Credit 500,000 Rial
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 500_000m, Note = "شارژ کامل" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Checkout with UseWalletBalance=true
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);

        var orderResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "پرداخت کامل کیف پول",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001052",
            UseWalletBalance = true
        }, TestJson.Options);
        orderResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var order = (await orderResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
        order.Status.Should().Be(OrderStatus.Processing);
        order.PaidAtUtc.Should().NotBeNull();
        order.WalletAmountUsed.Should().Be(200_000m);
        order.GatewayPayableAmount.Should().Be(0m);

        // Remaining wallet balance = 300,000
        var wallet = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
        wallet!.BalanceRial.Should().Be(300_000m);

        // Initiating gateway payment on already wallet-paid order -> 409 ORDER_ALREADY_PAID
        var initResp = await Client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest { OrderId = order.OrderId }, TestJson.Options);
        initResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await initResp.Content.ReadAsStringAsync()).Should().Contain("ORDER_ALREADY_PAID");

        // Timeline has Pending -> Processing
        var timeline = await Client.GetFromJsonAsync<List<OrderStatusHistoryDto>>($"/api/v1/orders/{order.OrderId}/timeline", TestJson.Options);
        timeline!.Select(h => h.ToStatus).Should().Equal(OrderStatus.Pending, OrderStatus.Processing);
    }

    private async Task<(string Token, int UserId)> RegisterCustomerWithIdAsync()
    {
        var token = await RegisterAndGetTokenAsync();
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.User.OrderByDescending(u => u.UserId).Select(u => u.UserId).FirstAsync();
        return (token, userId);
    }

    private async Task<int> CreateStoreProductAsync(string adminToken, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B105-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B105-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = name,
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = price, AddedQuantity = stock }, TestJson.Options))
            .Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        return offer!.ListingId;
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B105" };
        db.Province.Add(province);
        await db.SaveChangesAsync();

        var city = new City { CityName = "تهران", ProvinceId = province.ProvinceId };
        db.City.Add(city);
        await db.SaveChangesAsync();

        var userId = await db.User.Select(u => u.UserId).FirstAsync();
        var addr = new Address
        {
            UserId = userId,
            CityId = city.CityId,
            StreetAddress = "انبار مرکزی",
            Plaque = "1",
            Unit = "1",
            PostalCode = "1111111111",
            RecipientFirstName = "انبار",
            RecipientLastName = "مرکزی"
        };
        db.Address.Add(addr);
        await db.SaveChangesAsync();

        db.Warehouse.Add(new Warehouse
        {
            Name = "انبار مرکزی B105",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}