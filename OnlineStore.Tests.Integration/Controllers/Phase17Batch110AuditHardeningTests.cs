using Application.Entities;
using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Invoice;
using BusinessLogic.DTOs.Operations;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Return;
using BusinessLogic.DTOs.Store;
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

/// <summary>Phase 17 (Batch 110) — تست‌های سخت‌گیری امنیتی و مالی (معکوس‌سازی کارت‌به‌کارت، وصول COD، مرجوعی کیف پول، آپلود فیش، اتمیک‌بودن Bulk Stock).</summary>
public class Phase17Batch110AuditHardeningTests : ControllerIntegrationTestBase
{
    private static readonly byte[] MinimalPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public Phase17Batch110AuditHardeningTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task BankTransfer_RejectsUnsafeUrls_AllowsCustomerUpload_And_ReversesLedgerOnCancel()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var (otherToken, _) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"موتور برق {suffix}", 400_000m, stock: 5m);

        var original = await EnableAlternativePaymentsAsync(adminToken);
        try
        {
            // Credit 100k wallet for partial wallet + bank transfer
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
                new AdjustWalletRequest { AmountRial = 100_000m, Note = "B110" }, TestJson.Options))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            // Customer checks out BankTransfer with partial wallet (100k wallet + 300k bank)
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
            var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مشتری B110",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001101",
                PaymentMethod = OrderPaymentMethod.BankTransfer,
                UseWalletBalance = true
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            order!.WalletAmountUsed.Should().Be(100_000m);
            order.GatewayPayableAmount.Should().Be(300_000m);

            // Unsafe URLs rejected
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt",
                new SubmitBankTransferReceiptDto { Reference = "REF1", ReceiptImageUrl = "javascript:alert(1)" }, TestJson.Options))
                .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt",
                new SubmitBankTransferReceiptDto { Reference = "REF1", ReceiptImageUrl = "http://evil.example/r.png" }, TestJson.Options))
                .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

            // Another customer cannot upload receipt (404)
            using (var otherForm = BuildReceiptForm($"REF-{suffix}"))
            {
                Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
                (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/upload", otherForm))
                    .StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            // Owner uploads valid PNG receipt
            using (var ownerForm = BuildReceiptForm($"REF-{suffix}"))
            {
                Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
                var uploadResp = await Client.PostAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/upload", ownerForm);
                uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);
                var updated = (await uploadResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
                updated.BankTransferReceiptReference.Should().Be($"REF-{suffix}");
                updated.BankTransferReceiptUrl.Should().Be($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/file");
            }

            // Admin confirms transfer, then cancels order -> balanced BankTransferRefunded ledger entry + wallet restored
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/confirm",
                new ConfirmBankTransferDto { Note = "OK" }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            using (var scope = Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var revTx = await db.LedgerTransaction.Include(t => t.Lines)
                    .FirstOrDefaultAsync(t => t.OrderId == order.OrderId && t.Kind == LedgerKinds.BankTransferRefunded);
                revTx.Should().NotBeNull();
                revTx!.Lines.Sum(l => l.Debit).Should().Be(revTx.Lines.Sum(l => l.Credit));
                revTx.Lines.Should().Contain(l => l.Account == LedgerAccounts.CustomerRefundPayable && l.Credit == 300_000m);
                revTx.Lines.Should().Contain(l => l.Account == LedgerAccounts.CustomerWallet && l.Credit == 100_000m);
            }

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            var walletAfter = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
            walletAfter!.BalanceRial.Should().Be(100_000m);
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task CodOrder_NotCountedInAnalyticsBeforeDelivery_And_CollectedOnDelivery()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"کارواش خانگی {suffix}", 500_000m, stock: 5m);
        var original = await EnableAlternativePaymentsAsync(adminToken);

        try
        {
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var before = await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>("/api/v1/admin/analytics/overview", TestJson.Options);

            // Place COD order -> Processing, PaidAtUtc = null
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
            var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مشتری COD B110",
                ShippingAddress = "شیراز",
                ShippingPhoneNumber = "09120001102",
                PaymentMethod = OrderPaymentMethod.CashOnDelivery
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            order!.Status.Should().Be(OrderStatus.Processing);
            order.PaidAtUtc.Should().BeNull();

            // Before delivery: PaidOrders & GrossSalesRial MUST NOT increase
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var mid = await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>("/api/v1/admin/analytics/overview", TestJson.Options);
            mid!.PaidOrders.Should().Be(before!.PaidOrders);
            mid.GrossSalesRial.Should().Be(before.GrossSalesRial);

            // Mark seller group Shipped, then deliver order via admin endpoint
            using (var scope = Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var grp = await db.OrderSellerGroup.FirstAsync(g => g.OrderId == order.OrderId);
                grp.MarkShipped("تیپاکس", "TPX-110", DateTime.UtcNow);
                await db.SaveChangesAsync();
            }

            var deliverResp = await Client.PostAsync($"/api/v1/orders/{order.OrderId}/deliver", null);
            deliverResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var delivered = (await deliverResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
            delivered.PaidAtUtc.Should().NotBeNull();

            // Receipt is Paid & CodCollected ledger entry is balanced
            var receipt = await Client.GetFromJsonAsync<OrderReceiptDto>($"/api/v1/orders/{order.OrderId}/receipt", TestJson.Options);
            receipt!.Status.Should().Be(InvoiceStatus.Paid);

            using (var scope = Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var tx = await db.LedgerTransaction.Include(t => t.Lines)
                    .FirstOrDefaultAsync(t => t.OrderId == order.OrderId && t.Kind == LedgerKinds.CodCollected);
                tx.Should().NotBeNull();
                tx!.Lines.Sum(l => l.Debit).Should().Be(tx.Lines.Sum(l => l.Credit));
                tx.Lines.Should().Contain(l => l.Account == LedgerAccounts.Bank && l.Debit == 500_000m);
            }

            // Now analytics counts the collected COD order
            var after = await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>("/api/v1/admin/analytics/overview", TestJson.Options);
            after!.PaidOrders.Should().Be(before.PaidOrders + 1);
            after.GrossSalesRial.Should().Be(before.GrossSalesRial + 500_000m);
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task WalletPartialReturn_AutomaticallyCreditsWallet_And_BulkStockRollsBackOnFailure()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"پیچ‌گوشتی {suffix}", 100_000m, stock: 10m);

        // Bulk stock atomic rollback: [+5, -999] must fail and leave stock at 10
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var failBulk = await Client.PostAsJsonAsync("/api/v1/admin/catalog/bulk-stock", new BulkStockUpdateRequest
        {
            Items =
            [
                new BulkStockItemInput { ListingId = listingId, DeltaQuantity = 5m },
                new BulkStockItemInput { ListingId = listingId, DeltaQuantity = -999m }
            ]
        }, TestJson.Options);
        failBulk.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var avail = (await db.Inventory.Where(i => i.ListingId == listingId).Select(i => i.Quantity).ToListAsync()).Sum();
            avail.Should().Be(10m);
        }

        // Credit 500k wallet, buy qty=2 (200k), deliver, then return qty=1 (100k) -> wallet becomes 400k
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 500_000m, Note = "B110" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 2 }, TestJson.Options);
        var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مرجوعی کیف پول",
            ShippingAddress = "تبریز",
            ShippingPhoneNumber = "09120001103",
            UseWalletBalance = true
        }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        int groupId, orderItemId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var grp = await db.OrderSellerGroup.FirstAsync(g => g.OrderId == order!.OrderId);
            grp.MarkShipped("پست", "P-110", DateTime.UtcNow);
            groupId = grp.OrderSellerGroupId;
            orderItemId = await db.OrderItem.Where(i => i.OrderId == order!.OrderId).Select(i => i.OrderItemId).FirstAsync();
            await db.SaveChangesAsync();
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsync($"/api/v1/orders/{order!.OrderId}/deliver", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var reqResp = await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
        {
            OrderSellerGroupId = groupId,
            Reason = "ایراد ظاهری",
            Items = [new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 1 }]
        }, TestJson.Options);
        reqResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var retReq = (await reqResp.Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var decResp = await Client.PostAsJsonAsync($"/api/v1/return-requests/{retReq.ReturnRequestId}/decision", new DecideReturnRequestDto
        {
            Approved = true,
            Note = "تأیید مرجوعی",
            Items = retReq.Items.Select(i => new ReturnDecisionItemDto { ReturnRequestItemId = i.ReturnRequestItemId, Restock = true }).ToList()
        }, TestJson.Options);
        decResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Wallet should be 500k - 200k + 100k = 400k
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var walletFinal = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
        walletFinal!.BalanceRial.Should().Be(400_000m);
        walletFinal.Transactions.Items.Should().Contain(t => t.Type == WalletTransactionType.ReturnRefund && t.AmountRial == 100_000m);
    }

    private static MultipartFormDataContent BuildReceiptForm(string reference)
    {
        var form = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(MinimalPng);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(bytes, "file", "receipt.png");
        form.Add(new StringContent(reference), "reference");
        return form;
    }

    private async Task<PublicStoreSettingsDto> EnableAlternativePaymentsAsync(string adminToken)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var current = (await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options))!;
        (await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = current.StoreMode,
            StoreName = current.StoreName,
            CurrencyLabel = current.CurrencyLabel,
            EnableCod = true,
            EnableBankTransfer = true,
            BankTransferInstructions = "6037-9979-0000-0000"
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
        return current;
    }

    private async Task RestoreSettingsAsync(string adminToken, PublicStoreSettingsDto original)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = original.StoreMode,
            StoreName = original.StoreName,
            CurrencyLabel = original.CurrencyLabel,
            EnableCod = original.EnableCod,
            EnableBankTransfer = original.EnableBankTransfer,
            BankTransferInstructions = original.BankTransferInstructions
        }, TestJson.Options);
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
            new CreateProductCategoryDto { Name = $"Cat-B110-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B110-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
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

        var province = new Province { ProvinceName = "تهران-B110" };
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
            Name = "انبار مرکزی B110",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}