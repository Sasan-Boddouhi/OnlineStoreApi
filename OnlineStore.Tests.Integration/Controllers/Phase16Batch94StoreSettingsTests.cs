using Application.Entities;
using BusinessLogic.DTOs.App;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Store;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 16 (Batch 94) — تست‌های یکپارچهٔ تنظیمات فروشگاه، حالت دوگانه و آستانهٔ ارسال رایگان.</summary>
public class Phase16Batch94StoreSettingsTests : ControllerIntegrationTestBase
{
    public Phase16Batch94StoreSettingsTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GetStoreSettings_Anonymous_Returns200WithDefaults_AndAppConfigReflectsMode()
    {
        Client.DefaultRequestHeaders.Authorization = null;

        var response = await Client.GetAsync("/api/v1/store/settings");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var settings = await response.Content.ReadFromJsonAsync<PublicStoreSettingsDto>(TestJson.Options);
        settings.Should().NotBeNull();
        settings!.StoreMode.Should().Be(StoreMode.Marketplace);
        settings.StoreName.Should().NotBeNullOrWhiteSpace();
        settings.CurrencyLabel.Should().Be("ریال");

        var configResponse = await Client.GetAsync("/api/v1/app/config");
        configResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var config = await configResponse.Content.ReadFromJsonAsync<AppConfigDto>(TestJson.Options);
        config!.StoreMode.Should().Be(StoreMode.Marketplace);
    }

    [Fact]
    public async Task UpdateStoreSettings_Authorization_RejectsAnonymousAndCustomer()
    {
        var payload = new UpdateStoreSettingsDto
        {
            StoreMode = StoreMode.SingleVendor,
            StoreName = "پوشاک آریا",
            CurrencyLabel = "ریال"
        };

        Client.DefaultRequestHeaders.Authorization = null;
        (await Client.PutAsJsonAsync("/api/v1/admin/store/settings", payload, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var customerToken = await RegisterAndGetTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.PutAsJsonAsync("/api/v1/admin/store/settings", payload, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SingleVendorMode_PersistsBranding_BlocksMarketplaceEndpoints_AndRestoresWhenSwitchedBack()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();

        try
        {
            // 1) Switch to SingleVendor + full branding
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var updateResp = await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
            {
                StoreMode = StoreMode.SingleVendor,
                StoreName = "ابزار صنعتی پارس",
                Tagline = "تضمین اصالت ابزار",
                LogoUrl = "/assets/logo.svg",
                PrimaryColor = "#EA580C",
                SecondaryColor = "#1E293B",
                SupportPhone = "02188001122",
                SupportEmail = "info@tools.example.ir",
                SeoTitle = "ابزار صنعتی پارس | خرید آنلاین ابزار",
                FreeShippingThresholdRial = 5_000_000m,
                CurrencyLabel = "تومان"
            }, TestJson.Options);
            updateResp.StatusCode.Should().Be(HttpStatusCode.OK);

            // Public GET immediately reflects updated settings & mode (cache invalidated)
            Client.DefaultRequestHeaders.Authorization = null;
            var publicSettings = await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options);
            publicSettings!.StoreMode.Should().Be(StoreMode.SingleVendor);
            publicSettings.StoreName.Should().Be("ابزار صنعتی پارس");
            publicSettings.PrimaryColor.Should().Be("#EA580C");
            publicSettings.FreeShippingThresholdRial.Should().Be(5_000_000m);
            publicSettings.CurrencyLabel.Should().Be("تومان");

            var appConfig = await Client.GetFromJsonAsync<AppConfigDto>("/api/v1/app/config", TestJson.Options);
            appConfig!.StoreMode.Should().Be(StoreMode.SingleVendor);

            // 2) Marketplace endpoints are blocked with 409 MARKETPLACE_DISABLED
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);

            var createSellerResp = await Client.PostAsJsonAsync("/api/v1/sellers", new CreateSellerDto
            {
                StoreName = "فروشگاه غیرمجاز در حالت تک‌فروشنده"
            }, TestJson.Options);
            createSellerResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await createSellerResp.Content.ReadAsStringAsync()).Should().Contain("MARKETPLACE_DISABLED");

            var sellerMeOrdersResp = await Client.GetAsync("/api/v1/sellers/me/orders");
            sellerMeOrdersResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await sellerMeOrdersResp.Content.ReadAsStringAsync()).Should().Contain("MARKETPLACE_DISABLED");

            var payoutsResp = await Client.GetAsync("/api/v1/seller-payouts/my");
            payoutsResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await payoutsResp.Content.ReadAsStringAsync()).Should().Contain("MARKETPLACE_DISABLED");

            var dashResp = await Client.GetAsync("/api/v1/sellers/1/dashboard/summary");
            dashResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await dashResp.Content.ReadAsStringAsync()).Should().Contain("MARKETPLACE_DISABLED");

            var sellerOrderResp = await Client.GetAsync("/api/v1/sellers/orders/1");
            sellerOrderResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await sellerOrderResp.Content.ReadAsStringAsync()).Should().Contain("MARKETPLACE_DISABLED");

            // 3) Switch back to Marketplace -> endpoints are unblocked (no longer 409 MARKETPLACE_DISABLED)
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var revertResp = await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
            {
                StoreMode = StoreMode.Marketplace,
                StoreName = "فروشگاه آنلاین",
                CurrencyLabel = "ریال"
            }, TestJson.Options);
            revertResp.StatusCode.Should().Be(HttpStatusCode.OK);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            var createSellerAfterRevert = await Client.PostAsJsonAsync("/api/v1/sellers", new CreateSellerDto
            {
                StoreName = $"فروشگاه مجاز {Guid.NewGuid():N}"[..24]
            }, TestJson.Options);
            createSellerAfterRevert.StatusCode.Should().Be(HttpStatusCode.Created);
        }
        finally
        {
            await ResetStoreSettingsToDefaultAsync(adminToken);
        }
    }

    [Fact]
    public async Task UpsertStoreOffer_InSingleVendorMode_ProvisionsDefaultSeller_AndEnablesCheckoutWithFreeShipping()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();

        try
        {
            var (productId, variantId, shippingMethodId) = await SeedProductVariantAndPlatformWarehouseAsync();

            // 1) Configure SingleVendor mode + FreeShippingThreshold = 1_000_000 Rials
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var modeResp = await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
            {
                StoreMode = StoreMode.SingleVendor,
                StoreName = "بوتیک لباس ایرانی",
                FreeShippingThresholdRial = 1_000_000m,
                CurrencyLabel = "ریال"
            }, TestJson.Options);
            modeResp.StatusCode.Should().Be(HttpStatusCode.OK);

            // 2) Set price + stock directly on the variant without creating any seller or KYC
            var offerResp = await Client.PutAsJsonAsync(
                $"/api/v1/products/{productId}/variants/{variantId}/offer",
                new UpsertStoreOfferDto
                {
                    Price = 600_000m,
                    AddedQuantity = 10m
                },
                TestJson.Options);
            offerResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var offer = await offerResp.Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);
            offer.Should().NotBeNull();
            offer!.Price.Should().Be(600_000m);
            offer.AvailableQuantity.Should().Be(10m);

            // 3) Calling PUT again updates the SAME listing (no duplicate seller or listing)
            var offerUpdateResp = await Client.PutAsJsonAsync(
                $"/api/v1/products/{productId}/variants/{variantId}/offer",
                new UpsertStoreOfferDto
                {
                    Price = 600_000m,
                    AddedQuantity = 5m
                },
                TestJson.Options);
            offerUpdateResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedOffer = await offerUpdateResp.Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);
            updatedOffer!.ListingId.Should().Be(offer.ListingId);
            updatedOffer.SellerId.Should().Be(offer.SellerId);
            updatedOffer.AvailableQuantity.Should().Be(15m);

            // 4) Customer adds 1 item (600_000 < 1_000_000) -> Quote charges shipping (120_000)
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            var add1Resp = await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto
            {
                ListingId = offer.ListingId,
                Quantity = 1
            }, TestJson.Options);
            add1Resp.StatusCode.Should().Be(HttpStatusCode.OK);

            var quoteBelowResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest
            {
                ShippingMethodId = shippingMethodId
            }, TestJson.Options);
            quoteBelowResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var quoteBelow = await quoteBelowResp.Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options);
            quoteBelow!.ItemsTotal.Should().Be(600_000m);
            quoteBelow.ShippingTotal.Should().Be(120_000m);
            quoteBelow.PayableTotal.Should().Be(720_000m);

            // 5) Customer adds 1 more item (total 1_200_000 >= 1_000_000) -> Quote & Checkout have FREE shipping (0)
            var add2Resp = await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto
            {
                ListingId = offer.ListingId,
                Quantity = 1
            }, TestJson.Options);
            add2Resp.StatusCode.Should().Be(HttpStatusCode.OK);

            var quoteAboveResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest
            {
                ShippingMethodId = shippingMethodId
            }, TestJson.Options);
            quoteAboveResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var quoteAbove = await quoteAboveResp.Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options);
            quoteAbove!.ItemsTotal.Should().Be(1_200_000m);
            quoteAbove.ShippingTotal.Should().Be(0m);
            quoteAbove.PayableTotal.Should().Be(1_200_000m);

            var checkoutResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مشتری تستی",
                ShippingAddress = "تهران، خیابان ولیعصر",
                ShippingPhoneNumber = "09123456789",
                ShippingMethodId = shippingMethodId
            }, TestJson.Options);
            checkoutResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var order = await checkoutResp.Content.ReadFromJsonAsync<BusinessLogic.DTOs.Order.OrderDto>(TestJson.Options);
            order!.ShippingCost.Should().Be(0m);
            order.TotalAmount.Should().Be(1_200_000m);
        }
        finally
        {
            await ResetStoreSettingsToDefaultAsync(adminToken);
        }
    }

    private async Task ResetStoreSettingsToDefaultAsync(string adminToken)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = StoreMode.Marketplace,
            StoreName = "فروشگاه آنلاین",
            FreeShippingThresholdRial = null,
            CurrencyLabel = "ریال"
        }, TestJson.Options);
    }

    private async Task<(int ProductId, int VariantId, int ShippingMethodId)> SeedProductVariantAndPlatformWarehouseAsync()
    {
        var db = GetService<AppDbContext>();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var category = new ProductCategory { CategoryName = $"Cat-B94-{suffix}" };
        db.ProductCategory.Add(category);
        await db.SaveChangesAsync();

        var subcategory = new ProductSubcategory
        {
            CategoryId = category.CategoryId,
            SubcategoryName = $"Sub-B94-{suffix}"
        };
        db.ProductSubcategory.Add(subcategory);
        await db.SaveChangesAsync();

        var product = new Product
        {
            Name = $"تیشرت نخی {suffix}",
            Slug = $"tshirt-b94-{suffix}",
            SubcategoryId = subcategory.SubcategoryId,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        db.Product.Add(product);
        await db.SaveChangesAsync();

        var variant = new ProductVariant
        {
            ProductId = product.ProductId,
            Name = "سایز L - مشکی",
            Sku = $"SKU-B94-{suffix}",
            IsActive = true
        };
        db.ProductVariant.Add(variant);
        await db.SaveChangesAsync();

        if (!await db.Warehouse.AnyAsync(w => w.SellerId == null))
        {
            var province = new Province { ProvinceName = $"Prov-B94-{suffix}" };
            db.Province.Add(province);
            await db.SaveChangesAsync();

            var city = new City { CityName = $"City-B94-{suffix}", ProvinceId = province.ProvinceId };
            db.City.Add(city);
            await db.SaveChangesAsync();

            var owner = await db.User.FirstAsync();
            var address = new Address
            {
                CityId = city.CityId,
                StreetAddress = "خیابان آزادی",
                Plaque = "10",
                Unit = "1",
                PostalCode = "1234567890",
                RecipientFirstName = "انبار",
                RecipientLastName = "مرکزی",
                UserId = owner.UserId
            };
            db.Address.Add(address);
            await db.SaveChangesAsync();

            db.Warehouse.Add(new Warehouse
            {
                Name = $"Platform-B94-{suffix}",
                AddressId = address.AddressId,
                SellerId = null
            });
            await db.SaveChangesAsync();
        }

        var shipping = new ShippingMethod
        {
            Name = $"پست پیشتاز {suffix}",
            Slug = $"pishtaz-b94-{suffix}",
            BaseCost = 120_000m,
            EstimatedDays = 2,
            IsActive = true
        };
        db.ShippingMethod.Add(shipping);
        await db.SaveChangesAsync();

        return (product.ProductId, variant.VariantId, shipping.ShippingMethodId);
    }
}