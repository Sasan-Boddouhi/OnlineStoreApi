using Application.Entities;
using BusinessLogic.DTOs.Brand;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.Qa;
using BusinessLogic.DTOs.Search;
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

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Phase 17 (Batch 115) — تست‌های رگرسیون کاتالوگ عمومی: زیردستهٔ اختیاری برای پریست‌ها،
/// جست‌وجوی SKU/بارکد/برند، فیلتر هم‌زمان قیمت یک لیستینگ، سورت تخفیف با بازهٔ زمانی،
/// پاسخ رسمی فقط برای فروشندهٔ مالک، جلوگیری از چرخهٔ غیرمستقیم منو، و brand by-slug.
/// </summary>
public class Phase17Batch115UniversalCatalogTests : ControllerIntegrationTestBase
{
    public Phase17Batch115UniversalCatalogTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task PresetCategory_AllowsProductWithoutSubcategory_And_SearchMatchesSkuBarcodeBrand()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // Apply clothing preset (creates ProductCategory tree with 0 ProductSubcategory rows)
        var presetResp = await Client.PostAsync("/api/v1/admin/catalog/apply-preset/clothing", null);
        presetResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var tree = await Client.GetFromJsonAsync<List<CategoryTreeDto>>("/api/v1/categories/tree", TestJson.Options);
        var leafCategoryId = tree!.First().CategoryId;

        var brand = await (await Client.PostAsJsonAsync("/api/v1/brands", new CreateBrandDto
        {
            Name = $"برندتست-{suffix}",
            Slug = $"brand-b115-{suffix}"
        }, TestJson.Options)).Content.ReadFromJsonAsync<BrandDto>(TestJson.Options);

        // Brand by-slug endpoint
        Client.DefaultRequestHeaders.Authorization = null;
        var bySlugResp = await Client.GetAsync($"/api/v1/brands/by-slug/brand-b115-{suffix}");
        bySlugResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.GetAsync("/api/v1/brands/by-slug/missing-slug-xyz")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Create product with CategoryId ONLY (SubcategoryId = null!)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var createResp = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"کتان ویژه {suffix}",
            Unit = UnitOfMeasurement.Piece,
            CategoryId = leafCategoryId,
            SubcategoryId = null,
            BrandId = brand!.BrandId,
            Barcode = $"BC-{suffix}"
        }, TestJson.Options);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var product = (await createResp.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!;
        product.SubcategoryId.Should().BeNull();
        product.CategoryId.Should().Be(leafCategoryId);

        // Add variant with explicit SKU
        var sku = $"SKU-B115-{suffix}";
        (await Client.PostAsJsonAsync($"/api/v1/products/{product.ProductId}/variants", new CreateProductVariantDto
        {
            ProductId = product.ProductId,
            Name = "XL",
            Sku = sku
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.Created);

        // Both products?q= and search/suggest?q= match SKU, Barcode, and Brand.Name
        Client.DefaultRequestHeaders.Authorization = null;
        foreach (var query in new[] { sku, $"BC-{suffix}", $"برندتست-{suffix}" })
        {
            var list = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
                $"/api/v1/products?q={Uri.EscapeDataString(query)}", TestJson.Options);
            list!.Items.Should().Contain(p => p.ProductId == product.ProductId, $"products?q={query} should match");

            var suggest = await Client.GetFromJsonAsync<SearchSuggestionsDto>(
                $"/api/v1/search/suggest?q={Uri.EscapeDataString(query)}", TestJson.Options);
            suggest!.Products.Should().Contain(p => p.ProductId == product.ProductId, $"search/suggest?q={query} should match");
        }
    }

    [Fact]
    public async Task PriceRange_MatchesSingleListing_NotSplitAcrossTwoListings()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"CatPrice-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"محصول رنج قیمت {suffix}",
            Unit = UnitOfMeasurement.Piece,
            CategoryId = cat!.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var v1 = prod!.Variants.First().VariantId;
        var v2 = (await (await Client.PostAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants", new CreateProductVariantDto
        {
            ProductId = prod.ProductId,
            Name = "V2",
            Sku = $"PR2-{suffix}"
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductVariantDto>(TestJson.Options))!.VariantId;

        // Listing on v1 = 50,000; Listing on v2 = 200,000 -> NO single listing in [100,000, 150,000]!
        (await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants/{v1}/offer",
            new UpsertStoreOfferDto { Price = 50_000m, AddedQuantity = 5m }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants/{v2}/offer",
            new UpsertStoreOfferDto { Price = 200_000m, AddedQuantity = 5m }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = null;
        var filtered = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&minPrice=100000&maxPrice=150000", TestJson.Options);
        filtered!.Items.Should().NotContain(p => p.ProductId == prod.ProductId);

        var wide = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&minPrice=40000&maxPrice=60000", TestJson.Options);
        wide!.Items.Should().Contain(p => p.ProductId == prod.ProductId);
    }

    [Fact]
    public async Task ProductQa_MarksOnlyOwningSellerOfficial_And_MenuRejectsIndirectCycle()
    {
        var adminToken = await GetAdminTokenAsync();
        var (buyerToken, _) = await RegisterCustomerWithIdAsync();
        var (otherSellerToken, otherSellerUserId) = await RegisterCustomerWithIdAsync();
        var (owningSellerToken, owningSellerUserId) = await RegisterCustomerWithIdAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"CatQa-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"محصول QA {suffix}",
            Unit = UnitOfMeasurement.Piece,
            CategoryId = cat!.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var owningSeller = new Seller { UserId = owningSellerUserId, StoreName = $"Own-{suffix}", Status = SellerStatus.Approved, IsActive = true };
            var otherSeller = new Seller { UserId = otherSellerUserId, StoreName = $"Other-{suffix}", Status = SellerStatus.Approved, IsActive = true };
            db.Seller.AddRange(owningSeller, otherSeller);
            await db.SaveChangesAsync();

            db.SellerProduct.Add(new SellerProduct
            {
                SellerId = owningSeller.SellerId,
                VariantId = prod!.Variants.First().VariantId,
                Price = 100_000m,
                Status = SellerProductStatus.Active
            });
            await db.SaveChangesAsync();
        }

        // Buyer asks a question, admin approves it
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        var q = await (await Client.PostAsJsonAsync($"/api/v1/products/{prod!.ProductId}/questions",
            new CreateProductQuestionDto { Body = "گارانتی دارد؟" }, TestJson.Options)).Content.ReadFromJsonAsync<ProductQuestionDto>(TestJson.Options);
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await Client.PostAsJsonAsync($"/api/v1/admin/questions/{q!.ProductQuestionId}/moderate",
            new ModerateQaDto { Approved = true }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Unrelated approved seller answers -> MUST NOT be official
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherSellerToken);
        var otherAnswer = await (await Client.PostAsJsonAsync($"/api/v1/questions/{q.ProductQuestionId}/answers",
            new CreateProductAnswerDto { Body = "پاسخ فروشندهٔ دیگر" }, TestJson.Options)).Content.ReadFromJsonAsync<ProductAnswerDto>(TestJson.Options);
        otherAnswer!.IsOfficial.Should().BeFalse();

        // Owning approved seller answers -> MUST be official
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", owningSellerToken);
        var ownAnswer = await (await Client.PostAsJsonAsync($"/api/v1/questions/{q.ProductQuestionId}/answers",
            new CreateProductAnswerDto { Body = "بله، ۱۸ ماه گارانتی" }, TestJson.Options)).Content.ReadFromJsonAsync<ProductAnswerDto>(TestJson.Options);
        ownAnswer!.IsOfficial.Should().BeTrue();

        // Indirect menu cycle: A -> B -> A must return MENU_CYCLE_DETECTED
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var menuA = await (await Client.PostAsJsonAsync("/api/v1/admin/storefront/menus",
            new UpsertNavigationMenuItemDto { MenuLocation = MenuLocation.Header, Label = $"A-{suffix}", Url = "/a" }, TestJson.Options))
            .Content.ReadFromJsonAsync<NavigationMenuItemDto>(TestJson.Options);
        var menuB = await (await Client.PostAsJsonAsync("/api/v1/admin/storefront/menus",
            new UpsertNavigationMenuItemDto { MenuLocation = MenuLocation.Header, Label = $"B-{suffix}", Url = "/b", ParentId = menuA!.NavigationMenuItemId }, TestJson.Options))
            .Content.ReadFromJsonAsync<NavigationMenuItemDto>(TestJson.Options);

        var cycleResp = await Client.PutAsJsonAsync($"/api/v1/admin/storefront/menus/{menuA.NavigationMenuItemId}",
            new UpsertNavigationMenuItemDto { MenuLocation = MenuLocation.Header, Label = $"A-{suffix}", Url = "/a", ParentId = menuB!.NavigationMenuItemId }, TestJson.Options);
        cycleResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await cycleResp.Content.ReadAsStringAsync()).Should().Contain("MENU_CYCLE_DETECTED");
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

        var province = new Province { ProvinceName = "تهران-B115" };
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

        db.Warehouse.Add(new Warehouse { Name = "انبار مرکزی B115", AddressId = addr.AddressId, SellerId = null });
        await db.SaveChangesAsync();
    }
}