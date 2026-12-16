using Application.Entities;
using BusinessLogic.DTOs.Engagement;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Storefront;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 16 (Batch 98) — تست‌های یکپارچهٔ CMS ویترین، لیست علاقه‌مندی‌ها و اطلاع‌رسانی موجودشدن کالا متصل به Outbox.</summary>
public class Phase16Batch98StorefrontAndEngagementTests : ControllerIntegrationTestBase
{
    public Phase16Batch98StorefrontAndEngagementTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GetStorefrontBanners_Anonymous_Returns200()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var resp = await Client.GetAsync("/api/v1/storefront/banners");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task StorefrontCms_BannersPagesAndMenus_AdminCrud_AndPublicFiltering()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var now = Factory.Clock.GetUtcNow().UtcDateTime;

        // 1) Banners: 1 active now + 1 scheduled in the future
        var activeBannerResp = await Client.PostAsJsonAsync("/api/v1/admin/storefront/banners", new UpsertStoreBannerDto
        {
            Placement = BannerPlacement.HeroSlider,
            Title = $"حراج فصل {suffix}",
            ImageUrl = "/banners/hero1.jpg",
            LinkUrl = "/sale",
            SortOrder = 1,
            StartsAtUtc = now.AddHours(-1),
            EndsAtUtc = now.AddDays(5),
            IsActive = true
        }, TestJson.Options);
        activeBannerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var activeBanner = (await activeBannerResp.Content.ReadFromJsonAsync<StoreBannerDto>(TestJson.Options))!;

        var futureBannerResp = await Client.PostAsJsonAsync("/api/v1/admin/storefront/banners", new UpsertStoreBannerDto
        {
            Placement = BannerPlacement.HeroSlider,
            Title = $"بنر آینده {suffix}",
            ImageUrl = "/banners/future.jpg",
            StartsAtUtc = now.AddDays(10),
            EndsAtUtc = now.AddDays(20),
            IsActive = true
        }, TestJson.Options);
        futureBannerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var futureBanner = (await futureBannerResp.Content.ReadFromJsonAsync<StoreBannerDto>(TestJson.Options))!;

        // 2) Static pages: 1 published + 1 draft
        var pubPageResp = await Client.PostAsJsonAsync("/api/v1/admin/storefront/pages", new UpsertStaticPageDto
        {
            Slug = $"return-policy-{suffix}",
            Title = "رویه بازگشت کالا",
            ContentHtml = "<p>۷ روز ضمانت بازگشت کالا</p>",
            IsPublished = true
        }, TestJson.Options);
        pubPageResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var draftPageResp = await Client.PostAsJsonAsync("/api/v1/admin/storefront/pages", new UpsertStaticPageDto
        {
            Slug = $"draft-page-{suffix}",
            Title = "پیش‌نویس",
            ContentHtml = "<p>منتشر نشده</p>",
            IsPublished = false
        }, TestJson.Options);
        draftPageResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 3) Nested navigation menus (Header root -> child)
        var rootMenuResp = await Client.PostAsJsonAsync("/api/v1/admin/storefront/menus", new UpsertNavigationMenuItemDto
        {
            MenuLocation = MenuLocation.Header,
            Label = $"محصولات {suffix}",
            Url = "/products",
            SortOrder = 1
        }, TestJson.Options);
        rootMenuResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var rootMenu = (await rootMenuResp.Content.ReadFromJsonAsync<NavigationMenuItemDto>(TestJson.Options))!;

        var childMenuResp = await Client.PostAsJsonAsync("/api/v1/admin/storefront/menus", new UpsertNavigationMenuItemDto
        {
            MenuLocation = MenuLocation.Header,
            ParentId = rootMenu.NavigationMenuItemId,
            Label = $"تخفیف‌ها {suffix}",
            Url = "/products?hasDiscount=true",
            SortOrder = 1
        }, TestJson.Options);
        childMenuResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var childMenu = (await childMenuResp.Content.ReadFromJsonAsync<NavigationMenuItemDto>(TestJson.Options))!;

        // Public reads
        Client.DefaultRequestHeaders.Authorization = null;
        var publicBanners = await Client.GetFromJsonAsync<List<StoreBannerDto>>(
            "/api/v1/storefront/banners?placement=HeroSlider", TestJson.Options);
        publicBanners!.Should().Contain(b => b.StoreBannerId == activeBanner.StoreBannerId);
        publicBanners.Should().NotContain(b => b.StoreBannerId == futureBanner.StoreBannerId);

        var fetchedPage = await Client.GetFromJsonAsync<StaticPageDto>(
            $"/api/v1/storefront/pages/return-policy-{suffix}", TestJson.Options);
        fetchedPage!.Title.Should().Be("رویه بازگشت کالا");

        (await Client.GetAsync($"/api/v1/storefront/pages/draft-page-{suffix}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var headerMenus = await Client.GetFromJsonAsync<List<NavigationMenuItemDto>>(
            "/api/v1/storefront/menus?location=Header", TestJson.Options);
        var headerRoot = headerMenus!.Single(m => m.NavigationMenuItemId == rootMenu.NavigationMenuItemId);
        headerRoot.Children.Should().ContainSingle(c => c.NavigationMenuItemId == childMenu.NavigationMenuItemId);
    }

    [Fact]
    public async Task Wishlist_AndBackInStockAlert_RestockTriggersOutboxSms()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();

        // 1) Create a product with an out-of-stock variant
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var catResp = await Client.PostAsJsonAsync("/api/v1/categories", new CreateProductCategoryDto { Name = $"Cat-B98-{suffix}" }, TestJson.Options);
        var cat = (await catResp.Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options))!;
        var subResp = await Client.PostAsJsonAsync("/api/v1/subcategories", new CreateProductSubcategoryDto
        {
            SubcategoryName = $"Sub-B98-{suffix}",
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options);
        var sub = (await subResp.Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options))!;

        var prodResp = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"پیراهن کتان {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options);
        var prod = (await prodResp.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!;
        var variantId = prod.Variants.First().VariantId;

        // 2) Customer adds to wishlist (idempotent), lists, and removes
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var w1 = await Client.PostAsync($"/api/v1/wishlist/{prod.ProductId}", null);
        w1.StatusCode.Should().Be(HttpStatusCode.OK);
        var w2 = await Client.PostAsync($"/api/v1/wishlist/{prod.ProductId}", null);
        w2.StatusCode.Should().Be(HttpStatusCode.OK);

        var myWishlist = await Client.GetFromJsonAsync<List<WishlistItemDto>>("/api/v1/wishlist", TestJson.Options);
        myWishlist!.Should().ContainSingle(w => w.ProductId == prod.ProductId);

        (await Client.DeleteAsync($"/api/v1/wishlist/{prod.ProductId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 3) Guest subscribes to back-in-stock SMS alert for the out-of-stock variant
        const string guestPhone = "09128889801";
        Client.DefaultRequestHeaders.Authorization = null;
        var alertResp = await Client.PostAsJsonAsync(
            $"/api/v1/products/variants/{variantId}/stock-alert",
            new CreateStockAlertDto { PhoneNumber = guestPhone },
            TestJson.Options);
        alertResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var alert = (await alertResp.Content.ReadFromJsonAsync<StockAlertSubscriptionDto>(TestJson.Options))!;
        alert.NotifiedAtUtc.Should().BeNull();
        alert.MaskedPhoneNumber.Should().NotBe(guestPhone);

        // 4) Admin restocks the variant (0 -> 5) via direct store offer -> Outbox message created in-transaction!
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var offerResp = await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto
            {
                Price = 750_000m,
                AddedQuantity = 5m
            }, TestJson.Options);
        offerResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify OutboxMessage exists and dispatch it via IOutboxDispatcher
        var db = GetService<AppDbContext>();
        var outboxRow = await db.OutboxMessage.AsNoTracking()
            .SingleAsync(m => m.EventType == OutboxEventTypes.StockAvailable && m.RecipientPhone == guestPhone);
        outboxRow.Status.Should().Be(OutboxMessageStatus.Pending);

        var dispatcher = GetService<IOutboxDispatcher>();
        await dispatcher.DispatchBatchAsync();

        Factory.Sms.Messages.Should().Contain(m =>
            m.PhoneNumber == guestPhone && m.Text.Contains($"پیراهن کتان {suffix}"));

        var subAfter = await db.StockAlertSubscription.AsNoTracking()
            .SingleAsync(s => s.StockAlertSubscriptionId == alert.StockAlertSubscriptionId);
        subAfter.NotifiedAtUtc.Should().NotBeNull();
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        var db = GetService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var province = new Province { ProvinceName = $"Prov-B98-{suffix}" };
        db.Province.Add(province);
        await db.SaveChangesAsync();
        var city = new City { CityName = $"City-B98-{suffix}", ProvinceId = province.ProvinceId };
        db.City.Add(city);
        await db.SaveChangesAsync();
        var owner = await db.User.FirstAsync();
        var addr = new Address
        {
            CityId = city.CityId,
            StreetAddress = "خیابان آزادی",
            Plaque = "5",
            Unit = "1",
            PostalCode = "1234567890",
            RecipientFirstName = "انبار",
            RecipientLastName = "مرکزی",
            UserId = owner.UserId
        };
        db.Address.Add(addr);
        await db.SaveChangesAsync();
        db.Warehouse.Add(new Warehouse { Name = $"Platform-B98-{suffix}", AddressId = addr.AddressId, SellerId = null });
        await db.SaveChangesAsync();
    }
}