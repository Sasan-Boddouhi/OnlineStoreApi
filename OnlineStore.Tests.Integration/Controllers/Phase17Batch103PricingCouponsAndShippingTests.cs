using Application.Entities;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Coupon;
using BusinessLogic.DTOs.Listing;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shipping;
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

/// <summary>Phase 17 (Batch 103) — تست‌های یکپارچهٔ کوپن‌های هدفمند، نرخ ارسال بر اساس وزن/استان و قیمت‌گذاری پلکانی عمده‌فروشی.</summary>
public class Phase17Batch103PricingCouponsAndShippingTests : ControllerIntegrationTestBase
{
    public Phase17Batch103PricingCouponsAndShippingTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task WholesalePriceTiers_ApplyAutomaticallyAcrossCartQuoteAndCheckout()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var (listingId, _, _) = await CreateStoreProductAsync(adminToken, $"پیچ عمده {suffix}", 100_000m, stock: 50m);

        // Set wholesale tiers: >=5 => 80,000 ; >=10 => 65,000
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var tiersResp = await Client.PutAsJsonAsync($"/api/v1/listings/{listingId}/price-tiers", new ReplacePriceTiersRequest
        {
            Tiers =
            [
                new PriceTierItemInput { MinQuantity = 10, UnitPrice = 65_000m },
                new PriceTierItemInput { MinQuantity = 5, UnitPrice = 80_000m }
            ]
        }, TestJson.Options);
        tiersResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var tiers = (await tiersResp.Content.ReadFromJsonAsync<List<PriceTierDto>>(TestJson.Options))!;
        tiers.Select(t => t.MinQuantity).Should().Equal(5m, 10m);

        // Public GET returns tiers sorted ascending
        Client.DefaultRequestHeaders.Authorization = null;
        var publicTiers = await Client.GetFromJsonAsync<List<PriceTierDto>>($"/api/v1/listings/{listingId}/price-tiers", TestJson.Options);
        publicTiers.Should().HaveCount(2);

        // Customer adds qty=2 -> base price 100,000
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var addResp = await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 2 }, TestJson.Options);
        addResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cart2 = (await addResp.Content.ReadFromJsonAsync<CartDto>(TestJson.Options))!;
        cart2.Items.Single().UnitPrice.Should().Be(100_000m);
        cart2.TotalAmount.Should().Be(200_000m);

        // Increase to qty=5 -> tier 1 (80,000)
        var itemId = cart2.Items.Single().CartItemId;
        var upd5 = await Client.PutAsJsonAsync($"/api/v1/carts/items/{itemId}", new UpdateCartItemDto { Quantity = 5 }, TestJson.Options);
        upd5.StatusCode.Should().Be(HttpStatusCode.OK);
        var cart5 = (await upd5.Content.ReadFromJsonAsync<CartDto>(TestJson.Options))!;
        cart5.Items.Single().UnitPrice.Should().Be(80_000m);
        cart5.TotalAmount.Should().Be(400_000m);

        // Increase to qty=10 -> tier 2 (65,000)
        var upd10 = await Client.PutAsJsonAsync($"/api/v1/carts/items/{itemId}", new UpdateCartItemDto { Quantity = 10 }, TestJson.Options);
        upd10.StatusCode.Should().Be(HttpStatusCode.OK);
        var cart10 = (await upd10.Content.ReadFromJsonAsync<CartDto>(TestJson.Options))!;
        cart10.Items.Single().UnitPrice.Should().Be(65_000m);
        cart10.TotalAmount.Should().Be(650_000m);

        // Quote & Checkout both lock 650,000
        var quoteResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest(), TestJson.Options);
        quoteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var quote = (await quoteResp.Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options))!;
        quote.ItemsTotal.Should().Be(650_000m);

        var checkoutResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "خریدار عمده",
            ShippingAddress = "تهران، حسن‌آباد",
            ShippingPhoneNumber = "09120001031"
        }, TestJson.Options);
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var order = (await checkoutResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
        order.TotalAmount.Should().Be(650_000m);
    }

    [Fact]
    public async Task TargetedCategoryCoupon_And_FirstOrderOnlyCoupon_EnforceEligibility()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();

        // Create Parent -> Child category + another unrelated category
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var parentCat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Parent-B103-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var childCat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Child-B103-{suffix}", ParentCategoryId = parentCat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var otherCat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Other-B103-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var (childListingId, _, _) = await CreateStoreProductInCategoryAsync(adminToken, childCat!.ProductCategoryId, $"کالای زیرشاخه {suffix}", 200_000m, 10m);
        var (otherListingId, _, _) = await CreateStoreProductInCategoryAsync(adminToken, otherCat!.ProductCategoryId, $"کالای متفرقه {suffix}", 500_000m, 10m);

        // Targeted 20% coupon on Parent category (must include Child category items, exclude Other)
        var catCode = $"CAT{suffix.ToUpperInvariant()}";
        (await Client.PostAsJsonAsync("/api/v1/coupons", new CreateCouponDto
        {
            Code = catCode,
            DiscountPercentage = 20m,
            CategoryId = parentCat.ProductCategoryId,
            IsActive = true
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.Created);

        // FirstOrderOnly coupon
        var firstCode = $"FIRST{suffix.ToUpperInvariant()}";
        (await Client.PostAsJsonAsync("/api/v1/coupons", new CreateCouponDto
        {
            Code = firstCode,
            DiscountPercentage = 10m,
            FirstOrderOnly = true,
            IsActive = true
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.Created);

        // 1) Cart with ONLY Other product -> targeted coupon rejected with 422 COUPON_NOT_APPLICABLE
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = otherListingId, Quantity = 1 }, TestJson.Options);

        var rejectResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest { CouponCode = catCode }, TestJson.Options);
        rejectResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await rejectResp.Content.ReadAsStringAsync()).Should().Contain("COUPON_NOT_APPLICABLE");

        // 2) Add Child product (200,000) -> 20% applies ONLY to Child (40,000), NOT to Other (500,000)
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = childListingId, Quantity = 1 }, TestJson.Options);
        var quoteResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest { CouponCode = catCode }, TestJson.Options);
        quoteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var quote = (await quoteResp.Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options))!;
        quote.ItemsTotal.Should().Be(700_000m);
        quote.DiscountAmount.Should().Be(40_000m);
        quote.PayableTotal.Should().Be(660_000m);

        // 3) FirstOrderOnly succeeds on customer's first order
        var firstOrderResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری اول",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001032",
            CouponCode = firstCode
        }, TestJson.Options);
        firstOrderResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4) Second order with FirstOrderOnly -> rejected with 422 COUPON_FIRST_ORDER_ONLY
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = childListingId, Quantity = 1 }, TestJson.Options);
        var secondQuote = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest { CouponCode = firstCode }, TestJson.Options);
        secondQuote.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await secondQuote.Content.ReadAsStringAsync()).Should().Contain("COUPON_FIRST_ORDER_ONLY");
    }

    [Fact]
    public async Task ShippingZones_And_WeightSurcharge_CalculateAccurateShippingFee()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();

        // Seed 2 provinces directly
        int tehranId, remoteId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var p1 = new Province { ProvinceName = $"Tehran-{suffix}" };
            var p2 = new Province { ProvinceName = $"Remote-{suffix}" };
            db.Province.AddRange(p1, p2);
            await db.SaveChangesAsync();
            tehranId = p1.ProvinceId;
            remoteId = p2.ProvinceId;
        }

        // Create product with 1200g variant weight (qty=2 => 2400g => ceil(2.4) = 3kg billable)
        var (listingId, _, variantId) = await CreateStoreProductAsync(adminToken, $"دریل سنگین {suffix}", 300_000m, stock: 10m);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var variant = await db.ProductVariant.FirstAsync(v => v.VariantId == variantId);
            variant.WeightGrams = 1200;
            await db.SaveChangesAsync();
        }

        // Create shipping method: default BaseCost=30,000, CostPerKg=10,000
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var methodResp = await Client.PostAsJsonAsync("/api/v1/shipping-methods", new CreateShippingMethodDto
        {
            Name = $"پست پیشتاز {suffix}",
            Slug = $"pishtaz-{suffix}",
            BaseCost = 30_000m,
            CostPerKg = 10_000m,
            EstimatedDays = 2,
            IsActive = true
        }, TestJson.Options);
        methodResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var method = (await methodResp.Content.ReadFromJsonAsync<ShippingMethodDto>(TestJson.Options))!;

        try
        {
            // Configure Tehran zone: BaseCost=50,000, CostPerKg=15,000
            var z1 = await Client.PutAsJsonAsync($"/api/v1/shipping-methods/{method.ShippingMethodId}/zones/{tehranId}",
                new UpsertShippingMethodZoneDto { BaseCost = 50_000m, CostPerKg = 15_000m, EstimatedDays = 1, IsAvailable = true }, TestJson.Options);
            z1.StatusCode.Should().Be(HttpStatusCode.OK);

            // Configure Remote zone: IsAvailable=false
            var z2 = await Client.PutAsJsonAsync($"/api/v1/shipping-methods/{method.ShippingMethodId}/zones/{remoteId}",
                new UpsertShippingMethodZoneDto { BaseCost = 0m, CostPerKg = 0m, EstimatedDays = 5, IsAvailable = false }, TestJson.Options);
            z2.StatusCode.Should().Be(HttpStatusCode.OK);

            // Customer adds qty=2 (2400g => 3kg)
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 2 }, TestJson.Options);

            // Quote for Tehran: 50,000 + 3 * 15,000 = 95,000
            var tehranQuoteResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest
            {
                ShippingMethodId = method.ShippingMethodId,
                ProvinceId = tehranId
            }, TestJson.Options);
            tehranQuoteResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var tehranQuote = (await tehranQuoteResp.Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options))!;
            tehranQuote.ShippingTotal.Should().Be(95_000m);

            // Quote for Remote (unavailable) -> 422 SHIPPING_METHOD_NOT_AVAILABLE_IN_PROVINCE
            var remoteQuoteResp = await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest
            {
                ShippingMethodId = method.ShippingMethodId,
                ProvinceId = remoteId
            }, TestJson.Options);
            remoteQuoteResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await remoteQuoteResp.Content.ReadAsStringAsync()).Should().Contain("SHIPPING_METHOD_NOT_AVAILABLE_IN_PROVINCE");

            // Delete Tehran zone -> reverts to method default: 30,000 + 3 * 10,000 = 60,000
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.DeleteAsync($"/api/v1/shipping-methods/{method.ShippingMethodId}/zones/{tehranId}"))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);

            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            var fallbackQuote = await (await Client.PostAsJsonAsync("/api/v1/carts/quote", new CartQuoteRequest
            {
                ShippingMethodId = method.ShippingMethodId,
                ProvinceId = tehranId
            }, TestJson.Options)).Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options);
            fallbackQuote!.ShippingTotal.Should().Be(60_000m);
        }
        finally
        {
            // Deactivate shipping method so other tests in the shared factory aren't required to pass ShippingMethodId
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            await Client.DeleteAsync($"/api/v1/shipping-methods/{method.ShippingMethodId}");
        }
    }

    private async Task<(int ListingId, int ProductId, int VariantId)> CreateStoreProductAsync(
        string adminToken, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B103-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        return await CreateStoreProductInCategoryAsync(adminToken, cat!.ProductCategoryId, name, price, stock);
    }

    private async Task<(int ListingId, int ProductId, int VariantId)> CreateStoreProductInCategoryAsync(
        string adminToken, int categoryId, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B103-{suffix}", CategoryId = categoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = name,
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = categoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = price, AddedQuantity = stock }, TestJson.Options))
            .Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        return (offer!.ListingId, prod.ProductId, variantId);
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B103" };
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
            Name = "انبار مرکزی B103",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}