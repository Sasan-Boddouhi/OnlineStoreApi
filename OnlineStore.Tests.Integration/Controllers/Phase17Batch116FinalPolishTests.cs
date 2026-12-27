using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Listing;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Shipping;
using BusinessLogic.DTOs.Store;
using BusinessLogic.DTOs.Wallet;
using BusinessLogic.Services.Interfaces;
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

/// <summary>
/// Phase 17 (Batch 116) — تست‌های رگرسیون: ارسال وزن‌محور به‌ازای هر بستهٔ فروشنده،
/// عدم افشای کلید ذخیرهٔ فیش و پاک‌سازی فایل قبلی، نبود SellerPayout صوری در حالت SingleVendor،
/// ابطال کش محصول پس از به‌روزرسانی پیشنهاد فروشگاه، endpoint عمومی seller by-slug و کنترل نمایش لیستینگ.
/// </summary>
public class Phase17Batch116FinalPolishTests : ControllerIntegrationTestBase
{
    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
        0x00, 0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D,
        0xB0, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
        0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    public Phase17Batch116FinalPolishTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task MultiSellerShipping_CalculatesWeightPerSellerParcel_NotOrderTotalTimesSellers()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, _) = await RegisterCustomerWithIdAsync();
        var (_, seller1UserId) = await RegisterCustomerWithIdAsync();
        var (_, seller2UserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var shippingMethodId = 0;
        int listing1Id;
        int listing2Id;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var seller1 = new Seller { UserId = seller1UserId, StoreName = $"S1-{suffix}", Slug = $"s1-{suffix}", Status = SellerStatus.Approved, IsActive = true };
            var seller2 = new Seller { UserId = seller2UserId, StoreName = $"S2-{suffix}", Slug = $"s2-{suffix}", Status = SellerStatus.Approved, IsActive = true };
            db.Seller.AddRange(seller1, seller2);

            var method = new ShippingMethod { Name = $"Post-{suffix}", Slug = $"post-{suffix}", BaseCost = 20_000m, CostPerKg = 10_000m, IsActive = true };
            db.ShippingMethod.Add(method);

            var product = new Product { Name = $"WeightProd-{suffix}", SubcategoryId = 1, Unit = UnitOfMeasurement.Piece };
            db.Product.Add(product);
            await db.SaveChangesAsync();

            shippingMethodId = method.ShippingMethodId;

            var v1 = new ProductVariant { ProductId = product.ProductId, Name = "Light", Sku = $"LT-{suffix}", WeightGrams = 100 };
            var v2 = new ProductVariant { ProductId = product.ProductId, Name = "Heavy", Sku = $"HV-{suffix}", WeightGrams = 3000 };
            db.ProductVariant.AddRange(v1, v2);
            await db.SaveChangesAsync();

            var l1 = new SellerProduct { SellerId = seller1.SellerId, VariantId = v1.VariantId, Price = 100_000m, Status = SellerProductStatus.Active };
            var l2 = new SellerProduct { SellerId = seller2.SellerId, VariantId = v2.VariantId, Price = 100_000m, Status = SellerProductStatus.Active };
            db.SellerProduct.AddRange(l1, l2);
            await db.SaveChangesAsync();

            var warehouse = await db.Warehouse.FirstAsync(w => w.SellerId == null);
            db.Inventory.AddRange(new Inventory(l1.ListingId, warehouse.WarehouseId, 10m), new Inventory(l2.ListingId, warehouse.WarehouseId, 10m));
            await db.SaveChangesAsync();

            listing1Id = l1.ListingId;
            listing2Id = l2.ListingId;
        }

        // Seller1 = 100g -> ceil(0.1) = 1kg -> 20,000 + 10,000 = 30,000
        // Seller2 = 3000g -> ceil(3.0) = 3kg -> 20,000 + 30,000 = 50,000
        // Expected total = 80,000 (NOT 2 * (20,000 + 4 * 10,000) = 120,000)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing1Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listing2Id, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        var quoteResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest { ShippingMethodId = shippingMethodId }, TestJson.Options);
        quoteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var quote = (await quoteResp.Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options))!;
        quote.ShippingTotal.Should().Be(80_000m);
        quote.Groups.Select(g => g.ShippingAmount).OrderBy(x => x).Should().Equal(30_000m, 50_000m);

        var checkoutResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "خریدار وزن",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001161",
            ShippingMethodId = shippingMethodId
        }, TestJson.Options);
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var order = (await checkoutResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
        order.ShippingCost.Should().Be(80_000m);
    }

    [Fact]
    public async Task OrderDetails_FormatsPrivateReceiptUrl_And_SubmitReplacesAndDeletesOldPrivateFile()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, _) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await SetStoreSettingsAsync(adminToken, StoreMode.SingleVendor, enableBankTransfer: true);
        try
        {
            var (productId, listingId) = await CreateStoreProductAsync(adminToken, $"کالای فیش {suffix}", 200_000m, stock: 5m);
            productId.Should().BeGreaterThan(0);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            var order = (await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "خریدار فیش",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001162",
                PaymentMethod = OrderPaymentMethod.BankTransfer
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(MinimalPng);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(fileContent, "file", "receipt.png");
            form.Add(new StringContent($"REF-{suffix}"), "reference");

            var uploadResp = await Client.PostAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/upload", form);
            uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);

            var details = (await Client.GetFromJsonAsync<OrderDetailsDto>($"/api/v1/orders/{order.OrderId}", TestJson.Options))!;
            details.BankTransferReceiptUrl.Should().Be($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/file");
            details.BankTransferReceiptUrl.Should().NotStartWith("private:");

            (await Client.GetAsync(details.BankTransferReceiptUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

            // Replace with null -> old private file MUST be removed
            var replaceResp = await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt",
                new SubmitBankTransferReceiptDto
                {
                    Reference = $"REF2-{suffix}",
                    ReceiptImageUrl = null
                }, TestJson.Options);
            replaceResp.StatusCode.Should().Be(HttpStatusCode.OK);

            var updatedDetails = (await Client.GetFromJsonAsync<OrderDetailsDto>($"/api/v1/orders/{order.OrderId}", TestJson.Options))!;
            updatedDetails.BankTransferReceiptUrl.Should().BeNull();
            (await Client.GetAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/file")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task SingleVendor_DeliveringDefaultStoreOrder_CreatesNoPhantomPayout_And_ReversalUsesAvailableAccount()
    {
        var adminToken = await GetAdminTokenAsync();
        var (customerToken, customerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var original = await SetStoreSettingsAsync(adminToken, StoreMode.SingleVendor, enableBankTransfer: false);
        try
        {
            var (_, listingId) = await CreateStoreProductAsync(adminToken, $"کالای تک‌فروشنده {suffix}", 150_000m, stock: 5m);

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var wallet = scope.ServiceProvider.GetRequiredService<IWalletService>();
                await wallet.AdjustByAdminAsync(customerUserId, new AdjustWalletRequest
                {
                    AmountRial = 500_000m,
                    Note = "شارژ تست B116",
                    DeduplicationKey = $"b116-{suffix}"
                });
            }

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            (await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            var order = (await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "خریدار تک",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001163",
                PaymentMethod = OrderPaymentMethod.Wallet
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/ship", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/deliver", new { }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

            await using (var scope = Factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var payouts = await db.SellerPayout.AsNoTracking()
                    .Where(p => p.OrderSellerGroup != null && p.OrderSellerGroup.OrderId == order.OrderId)
                    .ToListAsync();
                payouts.Should().BeEmpty("SingleVendor default store seller must not accumulate phantom unpaid payouts");

                var deliveredTx = await db.LedgerTransaction.AsNoTracking()
                    .Where(t => t.OrderId == order.OrderId && t.Kind == LedgerKinds.SellerGroupDelivered)
                    .ToListAsync();
                deliveredTx.Should().HaveCount(1);

                // Verify LedgerService recognizes delivery from SellerGroupDelivered even without SellerPayout!
                var ledger = scope.ServiceProvider.GetRequiredService<ILedgerService>();
                var fullOrder = await db.Order.Include(o => o.SellerGroups).FirstAsync(o => o.OrderId == order.OrderId);
                await ledger.PostWalletOrderRefundedAsync(fullOrder, Factory.Clock.GetUtcNow().UtcDateTime);
                await db.SaveChangesAsync();

                var refundTx = await db.LedgerTransaction.AsNoTracking()
                    .Include(t => t.Lines)
                    .FirstAsync(t => t.OrderId == order.OrderId && t.Kind == LedgerKinds.WalletOrderRefunded);
                refundTx.Lines.Should().Contain(l => l.Account == LedgerAccounts.SellerPayableAvailable && l.Debit > 0m);
                refundTx.Lines.Should().NotContain(l => l.Account == LedgerAccounts.SellerPayable && l.Debit > 0m);
            }
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task UpsertStoreOffer_InvalidatesCachedProductDetail()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        var (productId, _) = await CreateStoreProductAsync(adminToken, $"کالای کش {suffix}", 100_000m, stock: 5m);
        Client.DefaultRequestHeaders.Authorization = null;
        var initial = (await Client.GetFromJsonAsync<ProductDto>($"/api/v1/products/{productId}", TestJson.Options))!;
        var variantId = initial.Variants.First().VariantId;
        initial.MinPrice.Should().Be(100_000m);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var updateResp = await Client.PutAsJsonAsync(
            $"/api/v1/products/{productId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = 250_000m, Status = SellerProductStatus.Active },
            TestJson.Options);
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = null;
        var refreshed = (await Client.GetFromJsonAsync<ProductDto>($"/api/v1/products/{productId}", TestJson.Options))!;
        refreshed.MinPrice.Should().Be(250_000m);
    }

    [Fact]
    public async Task SellerBySlug_And_ListingVisibility_EnforceApprovedActiveOnly()
    {
        var (ownerToken, ownerUserId) = await RegisterCustomerWithIdAsync();
        var (_, pendingUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        int inactiveListingId;
        int variantId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var approved = new Seller { UserId = ownerUserId, StoreName = $"Approved-{suffix}", Slug = $"approved-{suffix}", Status = SellerStatus.Approved, IsActive = true };
            var pending = new Seller { UserId = pendingUserId, StoreName = $"Pending-{suffix}", Slug = $"pending-{suffix}", Status = SellerStatus.Pending, IsActive = true };
            db.Seller.AddRange(approved, pending);

            var product = new Product { Name = $"VisProd-{suffix}", SubcategoryId = 1, Unit = UnitOfMeasurement.Piece };
            db.Product.Add(product);
            await db.SaveChangesAsync();

            var variant = new ProductVariant { ProductId = product.ProductId, Name = "Std", Sku = $"VIS-{suffix}" };
            var inactiveVariant = new ProductVariant { ProductId = product.ProductId, Name = "Alt", Sku = $"VIS2-{suffix}" };
            db.ProductVariant.AddRange(variant, inactiveVariant);
            await db.SaveChangesAsync();
            variantId = variant.VariantId;

            var activeSaleListing = new SellerProduct
            {
                SellerId = approved.SellerId,
                VariantId = variant.VariantId,
                Price = 80_000m,
                CompareAtPrice = 100_000m,
                Status = SellerProductStatus.Active
            };
            var inactiveListing = new SellerProduct
            {
                SellerId = approved.SellerId,
                VariantId = inactiveVariant.VariantId,
                Price = 90_000m,
                Status = SellerProductStatus.Inactive
            };
            var pendingSellerListing = new SellerProduct
            {
                SellerId = pending.SellerId,
                VariantId = variant.VariantId,
                Price = 50_000m,
                Status = SellerProductStatus.Active
            };
            db.SellerProduct.AddRange(activeSaleListing, inactiveListing, pendingSellerListing);
            await db.SaveChangesAsync();

            var wh = await db.Warehouse.FirstAsync(w => w.SellerId == null);
            db.Inventory.AddRange(
                new Inventory(activeSaleListing.ListingId, wh.WarehouseId, 5m),
                new Inventory(pendingSellerListing.ListingId, wh.WarehouseId, 5m));
            await db.SaveChangesAsync();
            inactiveListingId = inactiveListing.ListingId;
        }

        // Seller by-slug
        Client.DefaultRequestHeaders.Authorization = null;
        var okSlug = await Client.GetAsync($"/api/v1/sellers/by-slug/approved-{suffix}");
        okSlug.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.GetAsync($"/api/v1/sellers/by-slug/pending-{suffix}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetAsync("/api/v1/sellers/by-slug/non-existent-xyz")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Anonymous cannot read inactive listing; owner CAN
        (await Client.GetAsync($"/api/v1/listings/{inactiveListingId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        (await Client.GetAsync($"/api/v1/listings/{inactiveListingId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Listings by variant hide pending seller AND return sale fields
        Client.DefaultRequestHeaders.Authorization = null;
        var variantListings = (await Client.GetFromJsonAsync<List<VariantListingDto>>(
            $"/api/v1/listings/variant/{variantId}", TestJson.Options))!;
        variantListings.Should().HaveCount(1);
        variantListings[0].CompareAtPrice.Should().Be(100_000m);
        variantListings[0].DiscountPercent.Should().Be(20);
    }

    private async Task<(int ProductId, int ListingId)> CreateStoreProductAsync(string adminToken, string name, decimal price, decimal stock)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-{Guid.NewGuid():N}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = name,
            Unit = UnitOfMeasurement.Piece,
            CategoryId = cat!.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = price, AddedQuantity = stock, Status = SellerProductStatus.Active },
            TestJson.Options)).Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        return (prod.ProductId, offer!.ListingId);
    }

    private async Task<PublicStoreSettingsDto> SetStoreSettingsAsync(string adminToken, StoreMode mode, bool enableBankTransfer)
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var current = (await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options))!;

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var resp = await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = mode,
            StoreName = current.StoreName,
            CurrencyLabel = current.CurrencyLabel,
            EnableCod = current.EnableCod,
            EnableBankTransfer = enableBankTransfer,
            FreeShippingThresholdRial = current.FreeShippingThresholdRial
        }, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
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
            FreeShippingThresholdRial = original.FreeShippingThresholdRial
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

    private async Task EnsurePlatformWarehouseAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B116" };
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
            Name = "انبار مرکزی B116",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}