using Application.Entities;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Return;
using BusinessLogic.DTOs.Store;
using BusinessLogic.DTOs.Wallet;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Phase 17 (Batch 114) — تست‌های رگرسیون مالی، مرجوعی، کارت‌به‌کارت، COD و جاب‌های پاک‌سازی.
/// </summary>
public class Phase17Batch114FinancialHardeningTests : ControllerIntegrationTestBase
{
    public Phase17Batch114FinancialHardeningTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task BankTransfer_BlocksOnlineGateway_And_ProtectsSubmittedReceiptFromAbandonedOrderSweeper()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, _) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await EnableAlternativePaymentsAsync(adminToken, enableCod: true, enableBankTransfer: true);
        try
        {
            var listingId = await CreateStoreProductAsync(adminToken, $"دریل B114 {suffix}", 300_000m, stock: 5m);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
            var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "خریدار B114",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001141",
                PaymentMethod = OrderPaymentMethod.BankTransfer
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            // Unpaid BankTransfer MUST NOT initiate online gateway payment
            var initResp = await Client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest
            {
                OrderId = order!.OrderId
            }, TestJson.Options);
            initResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await initResp.Content.ReadAsStringAsync()).Should().Contain("ORDER_NOT_PAYABLE");

            // Customer submits receipt
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt",
                new SubmitBankTransferReceiptDto { Reference = $"B114-{suffix}" }, TestJson.Options))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            // Sweeper runs 2 hours later -> MUST NOT cancel submitted BankTransfer order
            var sweeper = new AbandonedOrderSweeper(
                Factory.Services.GetRequiredService<IServiceScopeFactory>(),
                Factory.Clock,
                NullLogger<AbandonedOrderSweeper>.Instance);
            await sweeper.SweepAsync(Factory.Clock.GetUtcNow().UtcDateTime.AddHours(2));

            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var fresh = await db.Order.AsNoTracking().FirstAsync(o => o.OrderId == order.OrderId);
            fresh.Status.Should().Be(OrderStatus.Pending);
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task TwoPartialWalletReturns_AutoSettleToWallet_PostDistinctLedgerEntries_And_AvoidDoubleCountInAnalytics()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var listingId = await CreateStoreProductAsync(adminToken, $"مینی‌فرز B114 {suffix}", 100_000m, stock: 5m);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 500_000m, Note = "B114-wallet" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 2 }, TestJson.Options);
        var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری کیف‌پول B114",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001142",
            PaymentMethod = OrderPaymentMethod.Wallet,
            UseWalletBalance = true
        }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        int groupId, orderItemId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var grp = await db.OrderSellerGroup.FirstAsync(g => g.OrderId == order!.OrderId);
            grp.MarkShipped("پست", "B114-T", Factory.Clock.GetUtcNow().UtcDateTime);
            groupId = grp.OrderSellerGroupId;
            orderItemId = await db.OrderItem.Where(i => i.OrderId == order!.OrderId).Select(i => i.OrderItemId).FirstAsync();
            await db.SaveChangesAsync();
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsync($"/api/v1/orders/{order!.OrderId}/deliver", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Fractional return on Piece item -> 422 QUANTITY_INVALID_FOR_UNIT
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var fracResp = await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
        {
            OrderSellerGroupId = groupId,
            Reason = "کسری نامعتبر",
            Items = [new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 0.5m }]
        }, TestJson.Options);
        fracResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await fracResp.Content.ReadAsStringAsync()).Should().Contain("QUANTITY_INVALID_FOR_UNIT");

        // Snapshot analytics refunds BEFORE our two returns
        var now = Factory.Clock.GetUtcNow().UtcDateTime;
        var from = Uri.EscapeDataString(now.AddDays(-1).ToString("O"));
        var to = Uri.EscapeDataString(now.AddDays(1).ToString("O"));
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var beforeOverview = await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>(
            $"/api/v1/admin/analytics/overview?fromUtc={from}&toUtc={to}", TestJson.Options);

        // Execute TWO separate partial returns of qty=1 each
        for (var i = 0; i < 2; i++)
        {
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            var req = await (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
            {
                OrderSellerGroupId = groupId,
                Reason = $"مرجوعی شماره {i + 1}",
                Items = [new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 1 }]
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var dec = await (await Client.PostAsJsonAsync($"/api/v1/return-requests/{req!.ReturnRequestId}/decision", new DecideReturnRequestDto
            {
                Approved = true,
                Note = $"تأیید {i + 1}",
                Items = req.Items.Select(x => new ReturnDecisionItemDto { ReturnRequestItemId = x.ReturnRequestItemId, Restock = true }).ToList()
            }, TestJson.Options)).Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options);

            dec!.RefundedAtUtc.Should().NotBeNull("full-wallet returns settle immediately to wallet");
            dec.RefundReference.Should().StartWith("WALLET:");
        }

        // OrderDetails: IsPaid stays true on Credited receipt, and ReturnedQuantity == 2
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var details = await Client.GetFromJsonAsync<OrderDetailsDto>($"/api/v1/orders/{order.OrderId}", TestJson.Options);
        details!.IsPaid.Should().BeTrue();
        details.Items.Single().ReturnedQuantity.Should().Be(2m);

        // Both returns must have DISTINCT ReturnRefundRequested ledger transactions crediting CustomerWallet
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var txs = await db.LedgerTransaction.Include(t => t.Lines)
                .Where(t => t.OrderId == order.OrderId && t.Kind == LedgerKinds.ReturnRefundRequested)
                .ToListAsync();
            txs.Should().HaveCount(2, "each ReturnRequest posts its own ledger entry via ReturnRequestId");
            txs.Select(t => t.ReturnRequestId).Distinct().Should().HaveCount(2);
            foreach (var tx in txs)
            {
                tx.Lines.Sum(l => l.Debit).Should().Be(tx.Lines.Sum(l => l.Credit));
                tx.Lines.Should().Contain(l => l.Account == LedgerAccounts.CustomerWallet && l.Credit == 100_000m);
                tx.Lines.Should().NotContain(l => l.Account == LedgerAccounts.CustomerRefundPayable);
            }
        }

        // Analytics refundsTotalRial must increase by EXACTLY 200,000 (not 400,000!)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var afterOverview = await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>(
            $"/api/v1/admin/analytics/overview?fromUtc={from}&toUtc={to}", TestJson.Options);
        (afterOverview!.RefundsTotalRial - beforeOverview!.RefundsTotalRial).Should().Be(200_000m);
    }

    [Fact]
    public async Task AbandonedPaymentSweeper_DoesNotCrashWhenReconcileThrowsWithoutActiveTransaction()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, _) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var listingId = await CreateStoreProductAsync(adminToken, $"سنگ‌فرز B114 {suffix}", 200_000m, stock: 5m);

        // Create two real Pending payments in SQLite aged 2 hours
        var pIds = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
            var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = $"مشتری {i}",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = $"0912000114{i + 5}"
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            var init = await (await Client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest
            {
                OrderId = order!.OrderId
            }, TestJson.Options)).Content.ReadFromJsonAsync<InitiatePaymentResultDto>(TestJson.Options);
            pIds.Add(init!.PaymentId);
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var oldTime = Factory.Clock.GetUtcNow().UtcDateTime.AddHours(-2);
            var payments = await db.Payment.Where(p => pIds.Contains(p.PaymentId)).ToListAsync();
            foreach (var p in payments)
                p.LastStateChangedAtUtc = oldTime;
            await db.SaveChangesAsync();
        }

        var p1 = pIds[0];
        var p2 = pIds[1];

        await using var runScope = Factory.Services.CreateAsyncScope();
        var uow = runScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var verifier = new Mock<IPaymentVerificationService>();
        verifier.Setup(v => v.ReconcileStalePaymentAsync(p1, It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("simulated failure"));
        verifier.Setup(v => v.ReconcileStalePaymentAsync(p2, It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PaymentReconciliationDto
            {
                Payment = new PaymentDto { PaymentId = p2 },
                Outcome = nameof(PaymentReconciliationOutcome.Cancelled)
            });

        var sweeper = new AbandonedPaymentSweeper(
            uow,
            verifier.Object,
            Factory.Clock,
            Options.Create(new AbandonedPaymentSettings { TimeoutMinutes = 30, MaxPaymentsPerSweep = 100 }),
            NullLogger<AbandonedPaymentSweeper>.Instance);

        var cancelled = await sweeper.SweepAsync();
        cancelled.Should().Be(1, "the failure on p1 must not crash the sweep before processing p2");
    }

    private async Task<PublicStoreSettingsDto> EnableAlternativePaymentsAsync(string adminToken, bool enableCod, bool enableBankTransfer)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var current = (await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options))!;
        var resp = await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreName = current.StoreName,
            StoreMode = current.StoreMode,
            CurrencyLabel = current.CurrencyLabel,
            PrimaryColor = current.PrimaryColor,
            SecondaryColor = current.SecondaryColor,
            FreeShippingThresholdRial = current.FreeShippingThresholdRial,
            EnableCod = enableCod,
            EnableBankTransfer = enableBankTransfer,
            BankTransferInstructions = "6037-9911-0000-1111"
        }, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return current;
    }

    private async Task RestoreSettingsAsync(string adminToken, PublicStoreSettingsDto original)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreName = original.StoreName,
            StoreMode = original.StoreMode,
            CurrencyLabel = original.CurrencyLabel,
            PrimaryColor = original.PrimaryColor,
            SecondaryColor = original.SecondaryColor,
            FreeShippingThresholdRial = original.FreeShippingThresholdRial,
            EnableCod = original.EnableCod,
            EnableBankTransfer = original.EnableBankTransfer,
            BankTransferInstructions = original.BankTransferInstructions
        }, TestJson.Options);
    }

    private async Task<int> CreateStoreProductAsync(string adminToken, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B114-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B114-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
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

    private async Task<(string Token, int UserId)> RegisterCustomerWithIdAsync()
    {
        var token = await RegisterAndGetTokenAsync();
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.User.OrderByDescending(u => u.UserId).Select(u => u.UserId).FirstAsync();
        return (token, userId);
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B114" };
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
            Name = "انبار مرکزی B114",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}