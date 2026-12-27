using Application.Entities;
using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shared;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 17 (Batch 100) — تست‌های یکپارچهٔ داشبورد تحلیلی و عملیاتی ادمین.</summary>
public class Phase17Batch100AdminAnalyticsTests : ControllerIntegrationTestBase
{
    public Phase17Batch100AdminAnalyticsTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task Analytics_RejectsAnonymousAndCustomer()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        (await Client.GetAsync("/api/v1/admin/analytics/overview"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var customerToken = await RegisterAndGetTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.GetAsync("/api/v1/admin/analytics/overview"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Analytics_OverviewSalesSeriesTopProductsAndLowStock_ReflectPaidOrderAndInventory()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();

        // 1) Admin creates product + direct store offer with price=400_000 and stock=3
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B100-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B100-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"آچار جغجغه {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = 400_000m, AddedQuantity = 3m }, TestJson.Options))
            .Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        // 2) Customer buys 2 units (remaining stock = 1) and completes payment
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        (await Client.PostAsJsonAsync("/api/v1/carts/items",
            new AddCartItemDto { ListingId = offer!.ListingId, Quantity = 2 }, TestJson.Options))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var orderResp = await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "خریدار تحلیلی",
            ShippingAddress = "تهران، میرداماد",
            ShippingPhoneNumber = "09120001001"
        }, TestJson.Options);
        orderResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var order = (await orderResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;

        var initResp = await Client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest
        {
            OrderId = order.OrderId
        }, TestJson.Options);
        initResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var init = (await initResp.Content.ReadFromJsonAsync<InitiatePaymentResultDto>(TestJson.Options))!;

        var verifyResp = await Client.PostAsync($"/api/v1/payments/verify?authority={Uri.EscapeDataString(init.Authority!)}", null);
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3) Query analytics as Admin
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var now = Factory.Clock.GetUtcNow().UtcDateTime;
        var from = Uri.EscapeDataString(now.AddDays(-2).ToString("O"));
        var to = Uri.EscapeDataString(now.AddDays(1).ToString("O"));

        var overview = await Client.GetFromJsonAsync<AdminAnalyticsOverviewDto>(
            $"/api/v1/admin/analytics/overview?fromUtc={from}&toUtc={to}", TestJson.Options);
        overview.Should().NotBeNull();
        overview!.PaidOrders.Should().BeGreaterOrEqualTo(1);
        overview.GrossSalesRial.Should().BeGreaterOrEqualTo(800_000m);
        overview.AverageOrderValueRial.Should().BeGreaterThan(0m);
        overview.ActiveProductsCount.Should().BeGreaterOrEqualTo(1);

        var series = await Client.GetFromJsonAsync<List<DailySalesPointDto>>(
            $"/api/v1/admin/analytics/sales-series?fromUtc={from}&toUtc={to}", TestJson.Options);
        series.Should().NotBeNull();
        series!.Count.Should().BeGreaterOrEqualTo(3);
        series.Sum(p => p.GrossSalesRial).Should().BeGreaterOrEqualTo(800_000m);

        var topProducts = await Client.GetFromJsonAsync<List<AdminTopProductDto>>(
            $"/api/v1/admin/analytics/top-products?fromUtc={from}&toUtc={to}&top=20", TestJson.Options);
        topProducts!.Should().Contain(p =>
            p.ProductId == prod.ProductId && p.QuantitySold == 2m && p.RevenueRial == 800_000m);

        // Remaining stock is 1 -> threshold=2 must include our listing!
        var lowStock = await Client.GetFromJsonAsync<PagedResult<LowStockItemDto>>(
            "/api/v1/admin/analytics/low-stock?threshold=2&pageSize=50", TestJson.Options);
        lowStock!.Items.Should().Contain(i =>
            i.ListingId == offer.ListingId && i.AvailableQuantity == 1m);

        // Invalid date range (from > to) returns 422
        var badRange = await Client.GetAsync($"/api/v1/admin/analytics/overview?fromUtc={to}&toUtc={from}");
        badRange.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        var db = GetService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var province = new Province { ProvinceName = $"Prov-B100-{suffix}" };
        db.Province.Add(province);
        await db.SaveChangesAsync();
        var city = new City { CityName = $"City-B100-{suffix}", ProvinceId = province.ProvinceId };
        db.City.Add(city);
        await db.SaveChangesAsync();
        var owner = await db.User.FirstAsync();
        var addr = new Address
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
        db.Address.Add(addr);
        await db.SaveChangesAsync();
        db.Warehouse.Add(new Warehouse { Name = $"Platform-B100-{suffix}", AddressId = addr.AddressId, SellerId = null });
        await db.SaveChangesAsync();
    }
}