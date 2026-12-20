using Application.Entities;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Operations;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.DTOs.Storefront;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 17 (Batch 104) — تست‌های یکپارچهٔ عملیات گروهی کاتالوگ، خروجی CSV، مانیتور/Retry صف Outbox و خوراک Sitemap سئو.</summary>
public class Phase17Batch104AdminOperationsTests : ControllerIntegrationTestBase
{
    public Phase17Batch104AdminOperationsTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task BulkPriceAndStock_DryRunAndApply_UpdateCatalogSafely()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"BulkCat-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"BulkSub-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"انبردست صنعتی {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = 100_000m, CompareAtPrice = 120_000m, AddedQuantity = 10m }, TestJson.Options))
            .Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        // 1) Missing filter -> 422 BULK_FILTER_REQUIRED
        var noFilterResp = await Client.PostAsJsonAsync("/api/v1/admin/catalog/bulk-price", new BulkPriceUpdateRequest
        {
            PercentageDelta = 10m
        }, TestJson.Options);
        noFilterResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await noFilterResp.Content.ReadAsStringAsync()).Should().Contain("BULK_FILTER_REQUIRED");

        // 2) DryRun +15% with 1000 rounding step -> previews 115,000 without saving
        var dryResp = await Client.PostAsJsonAsync("/api/v1/admin/catalog/bulk-price", new BulkPriceUpdateRequest
        {
            CategoryId = cat.ProductCategoryId,
            PercentageDelta = 15m,
            UpdateCompareAtPrice = true,
            RoundingStepRial = 1_000m,
            DryRun = true
        }, TestJson.Options);
        dryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var dry = (await dryResp.Content.ReadFromJsonAsync<BulkPriceUpdateResult>(TestJson.Options))!;
        dry.DryRun.Should().BeTrue();
        dry.MatchedCount.Should().Be(1);
        dry.UpdatedCount.Should().Be(0);
        dry.Items.Single().NewPrice.Should().Be(115_000m);
        dry.Items.Single().NewCompareAtPrice.Should().Be(138_000m);

        // Verify DB untouched
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.SellerProduct.AsNoTracking().FirstAsync(l => l.ListingId == offer!.ListingId))
                .Price.Should().Be(100_000m);
        }

        // 3) Real apply
        var applyResp = await Client.PostAsJsonAsync("/api/v1/admin/catalog/bulk-price", new BulkPriceUpdateRequest
        {
            CategoryId = cat.ProductCategoryId,
            PercentageDelta = 15m,
            UpdateCompareAtPrice = true,
            RoundingStepRial = 1_000m,
            DryRun = false
        }, TestJson.Options);
        applyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var applied = (await applyResp.Content.ReadFromJsonAsync<BulkPriceUpdateResult>(TestJson.Options))!;
        applied.UpdatedCount.Should().Be(1);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var updatedListing = await db.SellerProduct.AsNoTracking().FirstAsync(l => l.ListingId == offer!.ListingId);
            updatedListing.Price.Should().Be(115_000m);
            updatedListing.CompareAtPrice.Should().Be(138_000m);
        }

        // 4) Bulk stock: +5 then -3 => 10 + 5 - 3 = 12
        var stockResp = await Client.PostAsJsonAsync("/api/v1/admin/catalog/bulk-stock", new BulkStockUpdateRequest
        {
            Items =
            [
                new BulkStockItemInput { ListingId = offer!.ListingId, DeltaQuantity = 5m },
                new BulkStockItemInput { ListingId = offer.ListingId, DeltaQuantity = -3m }
            ]
        }, TestJson.Options);
        stockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var stockResult = (await stockResp.Content.ReadFromJsonAsync<BulkStockUpdateResult>(TestJson.Options))!;
        stockResult.UpdatedCount.Should().Be(2);
        stockResult.Items.Last().AvailableQuantity.Should().Be(12m);
    }

    [Fact]
    public async Task CsvExports_And_SitemapFeed_ReturnExpectedUtf8BomAndSlugs()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"CsvCat-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"CsvSub-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"آچار فرانسه {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = 250_000m, AddedQuantity = 5m }, TestJson.Options))
            .Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        // Published CMS page
        var pageSlug = $"guide-{suffix}";
        (await Client.PostAsJsonAsync("/api/v1/admin/storefront/pages", new UpsertStaticPageDto
        {
            Slug = pageSlug,
            Title = "راهنمای خرید",
            ContentHtml = "<h1>راهنما</h1>",
            IsPublished = true
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.Created);

        // Customer places an order so orders CSV has a row
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = offer!.ListingId, Quantity = 1 }, TestJson.Options);
        (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "سفارش CSV",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001041"
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Customer rejected on exports
        (await Client.GetAsync("/api/v1/admin/exports/orders")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Admin exports orders CSV
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var ordersResp = await Client.GetAsync("/api/v1/admin/exports/orders");
        ordersResp.StatusCode.Should().Be(HttpStatusCode.OK);
        ordersResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var orderBytes = await ordersResp.Content.ReadAsByteArrayAsync();
        orderBytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        var ordersCsv = Encoding.UTF8.GetString(orderBytes, 3, orderBytes.Length - 3);
        ordersCsv.Should().Contain("OrderId,OrderNumber").And.Contain("سفارش CSV");

        // Admin exports products CSV
        var prodResp = await Client.GetAsync($"/api/v1/admin/exports/products?categoryId={cat.ProductCategoryId}");
        prodResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var prodBytes = await prodResp.Content.ReadAsByteArrayAsync();
        prodBytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        var prodCsv = Encoding.UTF8.GetString(prodBytes, 3, prodBytes.Length - 3);
        prodCsv.Should().Contain($"آچار فرانسه {suffix}").And.Contain("250000");

        // Anonymous sitemap feed includes our product, category, and static page
        Client.DefaultRequestHeaders.Authorization = null;
        var sitemapResp = await Client.GetAsync("/api/v1/storefront/sitemap");
        sitemapResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sitemap = (await sitemapResp.Content.ReadFromJsonAsync<SitemapFeedDto>(TestJson.Options))!;
        sitemap.Products.Should().Contain(p => p.Slug == prod.Slug);
        sitemap.Categories.Should().Contain(c => c.Slug == cat.Slug);
        sitemap.Pages.Should().Contain(p => p.Slug == pageSlug);
    }

    [Fact]
    public async Task OutboxMonitor_MasksPhones_And_RetriesFailedMessageOnly()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        long failedId, pendingId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;

            var failed = new OutboxMessage
            {
                EventType = OutboxEventTypes.OrderPaid,
                RecipientPhone = "09123456789",
                PayloadJson = "{}",
                DeduplicationKey = $"b104-fail-{suffix}",
                CreatedAtUtc = now,
                NextAttemptAtUtc = now
            };
            failed.RecordFailure("Gateway timeout", now, maxAttempts: 1);

            var pending = new OutboxMessage
            {
                EventType = OutboxEventTypes.OrderShipped,
                RecipientPhone = "09129876543",
                PayloadJson = "{}",
                DeduplicationKey = $"b104-pend-{suffix}",
                CreatedAtUtc = now,
                NextAttemptAtUtc = now
            };

            db.OutboxMessage.AddRange(failed, pending);
            await db.SaveChangesAsync();
            failedId = failed.OutboxMessageId;
            pendingId = pending.OutboxMessageId;
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // List failed messages -> phone is masked
        var listResp = await Client.GetAsync("/api/v1/admin/outbox?status=Failed&pageSize=50");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await listResp.Content.ReadFromJsonAsync<PagedResult<OutboxMessageAdminDto>>(TestJson.Options))!;
        var failedItem = page.Items.Should().ContainSingle(i => i.OutboxMessageId == failedId).Subject;
        failedItem.MaskedRecipientPhone.Should().Be("0912***6789");
        failedItem.Status.Should().Be(OutboxMessageStatus.Failed);

        // Retry Failed -> becomes Pending with AttemptCount = 0
        var retryResp = await Client.PostAsync($"/api/v1/admin/outbox/{failedId}/retry", null);
        retryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var retried = (await retryResp.Content.ReadFromJsonAsync<OutboxMessageAdminDto>(TestJson.Options))!;
        retried.Status.Should().Be(OutboxMessageStatus.Pending);
        retried.AttemptCount.Should().Be(0);
        retried.LastError.Should().BeNull();

        // Retry Pending -> 409 OUTBOX_NOT_FAILED
        var conflictResp = await Client.PostAsync($"/api/v1/admin/outbox/{pendingId}/retry", null);
        conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await conflictResp.Content.ReadAsStringAsync()).Should().Contain("OUTBOX_NOT_FAILED");
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B104" };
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
            Name = "انبار مرکزی B104",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}