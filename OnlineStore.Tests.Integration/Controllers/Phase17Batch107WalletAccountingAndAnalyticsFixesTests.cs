using Application.Entities;
using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Invoice;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Qa;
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

/// <summary>Phase 17 (Batch 107) — تست‌های یکپارچهٔ تکمیل حسابداری کیف پول، رسید، جزئیات سفارش، Outbox و آنالیتیکس.</summary>
public class Phase17Batch107WalletAccountingAndAnalyticsFixesTests : ControllerIntegrationTestBase
{
    public Phase17Batch107WalletAccountingAndAnalyticsFixesTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task FullWalletOrder_EmitsPaidReceipt_Details_OutboxSms_And_BalancedLedger_And_ReversesOnCancel()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"چکش برقی {suffix}", 250_000m, stock: 5m);

        // Credit wallet 400,000
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 400_000m, Note = "شارژ B107" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Full wallet checkout
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
        var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری B107",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001071",
            UseWalletBalance = true
        }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        // 1) Order details must reflect WalletAmountUsed, GatewayPayableAmount=0, and IsPaid=true
        var details = await Client.GetFromJsonAsync<OrderDetailsDto>($"/api/v1/orders/{order!.OrderId}", TestJson.Options);
        details!.IsPaid.Should().BeTrue();
        details.WalletAmountUsed.Should().Be(250_000m);
        details.GatewayPayableAmount.Should().Be(0m);
        details.InvoiceNumber.Should().NotBeNullOrWhiteSpace();

        // 2) Order receipt endpoint must return 200 OK with Paid status
        var receiptResp = await Client.GetAsync($"/api/v1/orders/{order.OrderId}/receipt");
        receiptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var receipt = (await receiptResp.Content.ReadFromJsonAsync<OrderReceiptDto>(TestJson.Options))!;
        receipt.Status.Should().Be(InvoiceStatus.Paid);
        receipt.TotalAmount.Should().Be(250_000m);

        // 3) Outbox has Order.Paid SMS & Ledger has balanced WalletOrderPaid entry (no Unallocated)
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasOutbox = await db.OutboxMessage.AnyAsync(m =>
                m.EventType == OutboxEventTypes.OrderPaid && m.DeduplicationKey == $"order-paid:{order.OrderId}");
            hasOutbox.Should().BeTrue();

            var ledgerTx = await db.LedgerTransaction.Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.OrderId == order.OrderId && t.Kind == "WalletOrderPaid");
            ledgerTx.Should().NotBeNull();
            ledgerTx!.Lines.Sum(l => l.Debit).Should().Be(ledgerTx.Lines.Sum(l => l.Credit));
            ledgerTx.Lines.Should().Contain(l => l.Account == "CustomerWallet" && l.Debit == 250_000m);
            ledgerTx.Lines.Should().NotContain(l => l.Account == LedgerAccounts.Unallocated);
        }

        // 4) Cancel reverses ledger with WalletOrderRefunded and refunds wallet
        (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var revTx = await db.LedgerTransaction.Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.OrderId == order.OrderId && t.Kind == "WalletOrderRefunded");
            revTx.Should().NotBeNull();
            revTx!.Lines.Sum(l => l.Debit).Should().Be(revTx.Lines.Sum(l => l.Credit));
            revTx.Lines.Should().Contain(l => l.Account == "CustomerWallet" && l.Credit == 250_000m);
        }
    }

    [Fact]
    public async Task CombinedWalletAndGatewayPayment_HasZeroUnallocatedLedger_And_AnalyticsTracksPendingQuestions()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var (listingId, productId) = await CreateStoreProductWithIdAsync(adminToken, $"متر لیزری {suffix}", 300_000m, stock: 5m);

        // Credit wallet 100,000 (partial)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 100_000m, Note = "شارژ جزئی B107" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Customer asks a product question (status = Pending)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.PostAsJsonAsync($"/api/v1/products/{productId}/questions",
            new CreateProductQuestionDto { Body = $"آیا گارانتی دارد؟ {suffix}" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Partial wallet checkout (100k wallet + 200k gateway)
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
        var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "ترکیبی B107",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001072",
            UseWalletBalance = true
        }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        // Complete gateway payment for 200,000 remainder
        var init = await (await Client.PostAsJsonAsync("/api/v1/payments/initiate",
            new InitiatePaymentRequest { OrderId = order!.OrderId }, TestJson.Options))
            .Content.ReadFromJsonAsync<InitiatePaymentResultDto>(TestJson.Options);

        (await Client.PostAsync($"/api/v1/payments/verify?authority={init!.Authority}", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Ledger PaymentCaptured has GatewayClearing=200k + CustomerWallet=100k, ZERO Unallocated
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tx = await db.LedgerTransaction.Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.OrderId == order.OrderId && t.Kind == LedgerKinds.PaymentCaptured);
            tx.Should().NotBeNull();
            tx!.Lines.Sum(l => l.Debit).Should().Be(tx.Lines.Sum(l => l.Credit));
            tx.Lines.Should().Contain(l => l.Account == LedgerAccounts.GatewayClearing && l.Debit == 200_000m);
            tx.Lines.Should().Contain(l => l.Account == LedgerAccounts.CustomerWallet && l.Debit == 100_000m);
            tx.Lines.Should().NotContain(l => l.Account == LedgerAccounts.Unallocated);
        }

        // Analytics PendingOperations includes PendingProductQuestions >= 1
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var overview = await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>("/api/v1/admin/analytics/overview", TestJson.Options);
        overview!.PendingOperations.PendingProductQuestions.Should().BeGreaterThanOrEqualTo(1);
    }

    private async Task<(int ListingId, int ProductId)> CreateStoreProductWithIdAsync(string adminToken, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B107-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B107-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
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

        return (offer!.ListingId, prod.ProductId);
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
            new CreateProductCategoryDto { Name = $"Cat-B107-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B107-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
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

        var province = new Province { ProvinceName = "تهران-B107" };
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
            Name = "انبار مرکزی B107",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}