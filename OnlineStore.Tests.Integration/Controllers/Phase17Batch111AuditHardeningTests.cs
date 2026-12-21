using Application.Common.Constants;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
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
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Phase 17 (Batch 111) — تست‌های رگرسیون ممیزی: عدم بازگشت وجه مضاعف کیف پول، رد موجودی ناکافی Wallet،
/// ترتیب سند وصول COD چندفروشنده، کنترل مالکیت Bulk Price، هم‌راستایی Quote، و فیلدهای رسید و CSV.
/// </summary>
public class Phase17Batch111AuditHardeningTests : ControllerIntegrationTestBase
{
    public Phase17Batch111AuditHardeningTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task WalletPartialReturn_ThenOrderReturn_DoesNotDoubleRefund_And_BalancesLedger()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"پیچ‌گوشتی برقی {suffix}", 100_000m, stock: 5m);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 500_000m, Note = "B111" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 2 }, TestJson.Options);
        var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری B111",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001111",
            PaymentMethod = OrderPaymentMethod.Wallet,
            UseWalletBalance = true
        }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        order!.WalletAmountUsed.Should().Be(200_000m);
        order.GatewayPayableAmount.Should().Be(0m);
        order.PaidAtUtc.Should().NotBeNull();

        // Check receipt payment breakdown & WALLET reference
        var receipt = await Client.GetFromJsonAsync<OrderReceiptDto>($"/api/v1/orders/{order.OrderId}/receipt", TestJson.Options);
        receipt!.PaymentMethod.Should().Be(OrderPaymentMethod.Wallet);
        receipt.WalletAmountUsed.Should().Be(200_000m);
        receipt.GatewayPayableAmount.Should().Be(0m);
        receipt.PaymentReference.Should().Be("WALLET");

        int groupId, orderItemId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var grp = await db.OrderSellerGroup.FirstAsync(g => g.OrderId == order.OrderId);
            grp.MarkShipped("پست", "P-111", DateTime.UtcNow);
            groupId = grp.OrderSellerGroupId;
            orderItemId = await db.OrderItem.Where(i => i.OrderId == order.OrderId).Select(i => i.OrderItemId).FirstAsync();
            await db.SaveChangesAsync();
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/deliver", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Partial return for 1 of 2 units -> refunds 100k
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var reqResp = await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/return-requests", new CreateReturnRequestDto
        {
            OrderSellerGroupId = groupId,
            Reason = "بازگشت جزئی",
            Items = [new CreateReturnRequestItemDto { OrderItemId = orderItemId, Quantity = 1 }]
        }, TestJson.Options);
        reqResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var retReq = (await reqResp.Content.ReadFromJsonAsync<ReturnRequestDto>(TestJson.Options))!;

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/return-requests/{retReq.ReturnRequestId}/decision", new DecideReturnRequestDto
        {
            Approved = true,
            Note = "تأیید جزئی",
            Items = retReq.Items.Select(i => new ReturnDecisionItemDto { ReturnRequestItemId = i.ReturnRequestItemId, Restock = true }).ToList()
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Now admin marks the entire order returned -> MUST only refund remaining 100k, NOT 200k again!
        (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/return", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var walletAfter = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
        walletAfter!.BalanceRial.Should().Be(500_000m);

        var totalRefunded = walletAfter.Transactions.Items
            .Where(t => t.OrderId == order.OrderId && t.AmountRial > 0m)
            .Sum(t => t.AmountRial);
        totalRefunded.Should().Be(200_000m);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var txs = await db.LedgerTransaction.Include(t => t.Lines)
                .Where(t => t.OrderId == order.OrderId)
                .ToListAsync();
            txs.Should().NotBeEmpty();
            foreach (var tx in txs)
                tx.Lines.Sum(l => l.Debit).Should().Be(tx.Lines.Sum(l => l.Credit));
        }

        // Check Orders CSV includes accounting columns
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var csvBytes = await Client.GetByteArrayAsync("/api/v1/admin/exports/orders");
        var csv = Encoding.UTF8.GetString(csvBytes);
        csv.Should().Contain("PaymentMethod,WalletAmountUsedRial,PaidAtUtc");
        csv.Should().Contain("Wallet,200000,");
    }

    [Fact]
    public async Task WalletPaymentMethod_WithInsufficientBalance_IsRejected_WithoutDebiting()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"چکش برقی {suffix}", 200_000m, stock: 5m);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 50_000m, Note = "B111-insufficient" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);

        var resp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری ناکافی",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001112",
            PaymentMethod = OrderPaymentMethod.Wallet
        }, TestJson.Options);

        resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await resp.Content.ReadAsStringAsync();
        body.Should().Contain("INSUFFICIENT_WALLET_BALANCE");

        var walletAfter = await Client.GetFromJsonAsync<WalletSummaryDto>("/api/v1/wallet/me", TestJson.Options);
        walletAfter!.BalanceRial.Should().Be(50_000m);
    }

    [Fact]
    public async Task Quote_WithCodPaymentMethod_DoesNotEnforceGatewayMinimum_MatchesCheckout()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, userId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"انبرقفلی {suffix}", 200_000m, stock: 5m);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/wallets/{userId}/adjust",
            new AdjustWalletRequest { AmountRial = 195_000m, Note = "B111-quote" }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);

        var gatewayQuote = await (await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest
        {
            UseWalletBalance = true,
            PaymentMethod = OrderPaymentMethod.OnlineGateway
        }, TestJson.Options)).Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options);

        var codQuote = await (await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest
        {
            UseWalletBalance = true,
            PaymentMethod = OrderPaymentMethod.CashOnDelivery
        }, TestJson.Options)).Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options);

        codQuote!.WalletDeductionRial.Should().Be(195_000m);
        codQuote.GatewayPayableRial.Should().Be(5_000m);
        // Online gateway enforces minimum payable (10,000 Rial default), capping wallet deduction below 195,000 Rial
        gatewayQuote!.GatewayPayableRial.Should().BeGreaterOrEqualTo(10_000m);
        gatewayQuote.WalletDeductionRial.Should().BeLessThan(codQuote.WalletDeductionRial);
    }

    [Fact]
    public async Task BulkPriceUpdate_WithoutSellerManage_RejectsThirdPartyListing()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        int thirdPartyListingId;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.User.OrderByDescending(u => u.UserId).FirstAsync();
            var seller = new Seller
            {
                UserId = user.UserId,
                StoreName = $"ThirdParty-{suffix}",
                IsStoreDefault = false,
                Status = SellerStatus.Approved,
                CommissionRate = 0.1m
            };
            db.Seller.Add(seller);
            await db.SaveChangesAsync();

            var cat = new ProductCategory { CategoryName = $"CatTP-{suffix}" };
            db.ProductCategory.Add(cat);
            await db.SaveChangesAsync();

            var sub = new ProductSubcategory { SubcategoryName = $"SubTP-{suffix}", CategoryId = cat.CategoryId };
            db.ProductSubcategory.Add(sub);
            await db.SaveChangesAsync();

            var product = new Product { Name = $"ProdTP-{suffix}", Slug = $"prod-tp-{suffix}", SubcategoryId = sub.SubcategoryId, CategoryId = cat.CategoryId };
            db.Product.Add(product);
            await db.SaveChangesAsync();

            var variant = new ProductVariant { ProductId = product.ProductId, Name = "پیش‌فرض", Sku = $"TP-{suffix}", IsActive = true };
            db.ProductVariant.Add(variant);
            await db.SaveChangesAsync();

            var listing = new SellerProduct { SellerId = seller.SellerId, VariantId = variant.VariantId, Price = 100_000m, Status = SellerProductStatus.Active };
            db.SellerProduct.Add(listing);
            await db.SaveChangesAsync();
            thirdPartyListingId = listing.ListingId;

            var service = new AdminOperationsService(
                scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                scope.ServiceProvider.GetRequiredService<IInventoryService>(),
                new CatalogOnlyCurrentUser(),
                TimeProvider.System);

            var act = () => service.BulkUpdatePricesAsync(new BulkPriceUpdateRequest
            {
                ListingIds = [thirdPartyListingId],
                PercentageDelta = 10m,
                DryRun = false
            });

            await act.Should().ThrowAsync<ForbiddenException>();

            var fresh = await db.SellerProduct.AsNoTracking().FirstAsync(l => l.ListingId == thirdPartyListingId);
            fresh.Price.Should().Be(100_000m);
        }

        _ = adminToken;
    }

    [Fact]
    public async Task MultiVendorCod_DefersPayoutUntilFinalDelivery_And_PostsCodCollectedBeforeSellerDelivered()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, _) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await EnableMarketplaceAndCodAsync(adminToken);
        try
        {
            var storeListingId = await CreateStoreProductAsync(adminToken, $"کالای اول {suffix}", 150_000m, stock: 5m);
            int sellerBUserId, sellerBId, sellerBListingId;

            using (var scope = Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var sellerBUser = new User
                {
                    PhoneNumber = $"0913{Random.Shared.Next(1000000, 9999999)}",
                    Email = $"sellerb-{suffix}@test.local",
                    PasswordHash = "hash",
                    FirstName = "فروشنده",
                    LastName = "دوم",
                    IsActive = true
                };
                db.User.Add(sellerBUser);
                await db.SaveChangesAsync();
                sellerBUserId = sellerBUser.UserId;

                var sellerB = new Seller
                {
                    UserId = sellerBUserId,
                    StoreName = $"SellerB-{suffix}",
                    IsStoreDefault = false,
                    Status = SellerStatus.Approved,
                    CommissionRate = 0.1m
                };
                db.Seller.Add(sellerB);
                await db.SaveChangesAsync();
                sellerBId = sellerB.SellerId;

                var cat = await db.ProductCategory.FirstAsync();
                var sub = await db.ProductSubcategory.FirstAsync(s => s.CategoryId == cat.CategoryId);
                var prod = new Product { Name = $"کالای دوم {suffix}", Slug = $"prod-b-{suffix}", CategoryId = cat.CategoryId, SubcategoryId = sub.SubcategoryId };
                db.Product.Add(prod);
                await db.SaveChangesAsync();

                var variant = new ProductVariant { ProductId = prod.ProductId, Name = "پیش‌فرض", Sku = $"SB-{suffix}", IsActive = true };
                db.ProductVariant.Add(variant);
                await db.SaveChangesAsync();

                var listing = new SellerProduct { SellerId = sellerBId, VariantId = variant.VariantId, Price = 250_000m, Status = SellerProductStatus.Active };
                db.SellerProduct.Add(listing);
                await db.SaveChangesAsync();
                sellerBListingId = listing.ListingId;

                var warehouse = await db.Warehouse.FirstAsync(w => w.SellerId == null);
                db.Inventory.Add(new Inventory(sellerBListingId, warehouse.WarehouseId, 5m));
                await db.SaveChangesAsync();
            }

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = storeListingId, Quantity = 1 }, TestJson.Options);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = sellerBListingId, Quantity = 1 }, TestJson.Options);
            var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مشتری چندفروشنده",
                ShippingAddress = "اصفهان",
                ShippingPhoneNumber = "09120001113",
                PaymentMethod = OrderPaymentMethod.CashOnDelivery
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            int sellerAUserId, groupAId, groupBId;
            using (var scope = Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var groups = await db.OrderSellerGroup
                    .Include(g => g.Order)
                    .Where(g => g.OrderId == order!.OrderId)
                    .OrderBy(g => g.OrderSellerGroupId)
                    .ToListAsync();
                groups.Should().HaveCount(2);

                var groupA = groups.First(g => g.SellerId != sellerBId);
                var groupB = groups.First(g => g.SellerId == sellerBId);
                groupAId = groupA.OrderSellerGroupId;
                groupBId = groupB.OrderSellerGroupId;
                sellerAUserId = await db.Seller.Where(s => s.SellerId == groupA.SellerId).Select(s => s.UserId).FirstAsync();

                groupA.MarkShipped("پست", "PA-111", DateTime.UtcNow);
                groupB.MarkShipped("پست", "PB-111", DateTime.UtcNow);
                await db.SaveChangesAsync();
            }

            // Phase 17 (Batch 114): Seller MUST NOT mark COD delivered/collected without admin (SellerManage).
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var sellerDashboard = new SellerDashboardService(
                    scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                    new SellerUser(sellerAUserId),
                    NullLogger<SellerDashboardService>.Instance,
                    scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Application.Options.PayoutSettings>>(),
                    scope.ServiceProvider.GetRequiredService<ILedgerService>(),
                    TimeProvider.System,
                    scope.ServiceProvider.GetRequiredService<INotificationOutboxService>(),
                    scope.ServiceProvider.GetRequiredService<IReceiptNumberGenerator>());

                var act = () => sellerDashboard.DeliverSellerGroupAsync(order!.OrderId, groupAId);
                await act.Should().ThrowAsync<ForbiddenException>();
            }

            // Deliver Seller A first as admin via SellerDashboardService -> MUST NOT mark order paid or create SellerPayout yet!
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var dashboardA = new SellerDashboardService(
                    scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                    new SellerManageAdmin(sellerAUserId),
                    NullLogger<SellerDashboardService>.Instance,
                    scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Application.Options.PayoutSettings>>(),
                    scope.ServiceProvider.GetRequiredService<ILedgerService>(),
                    TimeProvider.System,
                    scope.ServiceProvider.GetRequiredService<INotificationOutboxService>(),
                    scope.ServiceProvider.GetRequiredService<IReceiptNumberGenerator>());

                await dashboardA.DeliverSellerGroupAsync(order!.OrderId, groupAId);

                var midOrder = await db.Order.AsNoTracking().FirstAsync(o => o.OrderId == order.OrderId);
                midOrder.PaidAtUtc.Should().BeNull();
                (await db.SellerPayout.CountAsync(p => p.OrderSellerGroupId == groupAId || p.OrderSellerGroupId == groupBId)).Should().Be(0);
                (await db.LedgerTransaction.AnyAsync(t => t.OrderId == order.OrderId && t.Kind == LedgerKinds.CodCollected)).Should().BeFalse();
            }

            // Deliver Seller B as admin -> NOW CodCollected posts FIRST, then SellerGroupDelivered + SellerPayout for BOTH groups!
            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var dashboardB = new SellerDashboardService(
                    scope.ServiceProvider.GetRequiredService<IUnitOfWork>(),
                    new SellerManageAdmin(sellerBUserId),
                    NullLogger<SellerDashboardService>.Instance,
                    scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Application.Options.PayoutSettings>>(),
                    scope.ServiceProvider.GetRequiredService<ILedgerService>(),
                    TimeProvider.System,
                    scope.ServiceProvider.GetRequiredService<INotificationOutboxService>(),
                    scope.ServiceProvider.GetRequiredService<IReceiptNumberGenerator>());

                await dashboardB.DeliverSellerGroupAsync(order!.OrderId, groupBId);

                var finalOrder = await db.Order.AsNoTracking().FirstAsync(o => o.OrderId == order.OrderId);
                finalOrder.PaidAtUtc.Should().NotBeNull();
                finalOrder.Status.Should().Be(OrderStatus.Delivered);

                var payouts = await db.SellerPayout.Where(p => p.OrderSellerGroupId == groupAId || p.OrderSellerGroupId == groupBId).ToListAsync();
                payouts.Should().HaveCount(2);

                var txs = await db.LedgerTransaction.Include(t => t.Lines)
                    .Where(t => t.OrderId == order.OrderId)
                    .OrderBy(t => t.LedgerTransactionId)
                    .ToListAsync();
                var codTx = txs.FirstOrDefault(t => t.Kind == LedgerKinds.CodCollected);
                codTx.Should().NotBeNull();
                var deliveredTxs = txs.Where(t => t.Kind == LedgerKinds.SellerGroupDelivered).ToList();
                deliveredTxs.Should().HaveCount(2);
                codTx!.LedgerTransactionId.Should().BeLessThan(deliveredTxs.Min(t => t.LedgerTransactionId));
                foreach (var tx in txs)
                    tx.Lines.Sum(l => l.Debit).Should().Be(tx.Lines.Sum(l => l.Credit));
            }
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    private sealed class CatalogOnlyCurrentUser : ICurrentUserService
    {
        public int GetCurrentUserId() => 1;
        public int? TryGetCurrentUserId() => 1;
        public string GetCurrentUserName() => "CatalogManager";
        public string? GetCurrentUserRole() => "CatalogManager";
        public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
            => Task.FromResult(permission == PermissionCodes.CatalogProductsWrite);
        public bool HasPermission(string permission) => permission == PermissionCodes.CatalogProductsWrite;
    }

    private sealed class SellerUser(int userId) : ICurrentUserService
    {
        public int GetCurrentUserId() => userId;
        public int? TryGetCurrentUserId() => userId;
        public string GetCurrentUserName() => $"seller-{userId}";
        public string? GetCurrentUserRole() => "Seller";
        public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
        public bool HasPermission(string permission) => false;
    }

    private sealed class SellerManageAdmin(int userId) : ICurrentUserService
    {
        public int GetCurrentUserId() => userId;
        public int? TryGetCurrentUserId() => userId;
        public string GetCurrentUserName() => $"admin-{userId}";
        public string? GetCurrentUserRole() => "Admin";
        public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
            => Task.FromResult(permission == PermissionCodes.SellerManage);
        public bool HasPermission(string permission) => permission == PermissionCodes.SellerManage;
    }

    private async Task<PublicStoreSettingsDto> EnableMarketplaceAndCodAsync(string adminToken)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var current = (await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options))!;
        (await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = StoreMode.Marketplace,
            StoreName = current.StoreName,
            CurrencyLabel = current.CurrencyLabel,
            EnableCod = true,
            EnableBankTransfer = current.EnableBankTransfer,
            BankTransferInstructions = current.BankTransferInstructions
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
            new CreateProductCategoryDto { Name = $"Cat-B111-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B111-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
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

        var province = new Province { ProvinceName = "تهران-B111" };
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
            Name = "انبار مرکزی B111",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}