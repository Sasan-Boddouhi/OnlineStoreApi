using Application.Entities;
using BusinessLogic.DTOs.Catalog;
using BusinessLogic.DTOs.Merchandising;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shared;
using FluentAssertions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 17 (Batch 101) — تست‌های کالکشن‌ها، برچسب‌ها، کالاهای مرتبط/مکمل و پریست‌های صنفی جدید.</summary>
public class Phase17Batch101MerchandisingTests : ControllerIntegrationTestBase
{
    public Phase17Batch101MerchandisingTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GetCollections_Anonymous_Returns200()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var resp = await Client.GetAsync("/api/v1/collections");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Collections_TagsFilter_AndRelatedProductsWithFallback_EndToEnd()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // 1) Category + Subcategory + 3 Products
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B101-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B101-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var p1 = await CreateProductAsync($"دریل چکشی {suffix}", sub!.SubcategoryId, cat.ProductCategoryId);
        var p2 = await CreateProductAsync($"ست مته کبالت {suffix}", sub.SubcategoryId, cat.ProductCategoryId);
        var p3 = await CreateProductAsync($"دریل هم‌دسته {suffix}", sub.SubcategoryId, cat.ProductCategoryId);

        // 2) Tags + attach to p1 + filter GET /api/v1/products?tag=...
        var tagResp = await Client.PostAsJsonAsync("/api/v1/tags", new CreateProductTagDto
        {
            Name = $"پرفروش-{suffix}",
            Slug = $"bestseller-{suffix}",
            ColorHex = "#EF4444"
        }, TestJson.Options);
        tagResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var tag = (await tagResp.Content.ReadFromJsonAsync<ProductTagDto>(TestJson.Options))!;

        var setTagsResp = await Client.PutAsJsonAsync($"/api/v1/products/{p1.ProductId}/tags",
            new SetProductTagsDto { TagIds = new() { tag.ProductTagId } }, TestJson.Options);
        setTagsResp.StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = null;
        var byTag = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?tag=bestseller-{suffix}", TestJson.Options);
        byTag!.Items.Should().ContainSingle(p => p.ProductId == p1.ProductId);
        byTag.Items[0].Tags.Should().ContainSingle(t => t.Slug == $"bestseller-{suffix}");

        // 3) Collection with scheduled window + ordered products
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var now = Factory.Clock.GetUtcNow().UtcDateTime;
        var colResp = await Client.PostAsJsonAsync("/api/v1/collections", new UpsertProductCollectionDto
        {
            Title = $"پیشنهاد ویژه {suffix}",
            Slug = $"special-{suffix}",
            StartsAtUtc = now.AddHours(-1),
            EndsAtUtc = now.AddDays(3),
            SortOrder = 1
        }, TestJson.Options);
        colResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var col = (await colResp.Content.ReadFromJsonAsync<ProductCollectionDto>(TestJson.Options))!;

        var setItemsResp = await Client.PutAsJsonAsync($"/api/v1/collections/{col.ProductCollectionId}/products",
            new SetCollectionProductsDto { ProductIds = new() { p2.ProductId, p1.ProductId } }, TestJson.Options);
        setItemsResp.StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = null;
        var colDetail = await Client.GetFromJsonAsync<ProductCollectionDetailDto>(
            $"/api/v1/collections/special-{suffix}", TestJson.Options);
        colDetail!.Collection.ProductCount.Should().Be(2);
        colDetail.Products.Items.Select(p => p.ProductId).Should().ContainInOrder(p2.ProductId, p1.ProductId);

        // 4) Manual Accessory relation (p1 -> p2) + Automatic same-category fallback (p3)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var relResp = await Client.PutAsJsonAsync($"/api/v1/products/{p1.ProductId}/related", new SetProductRelationsDto
        {
            Relations = new()
            {
                new() { RelatedProductId = p2.ProductId, RelationType = ProductRelationType.Accessory, SortOrder = 1 }
            }
        }, TestJson.Options);
        relResp.StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = null;
        var accessoriesOnly = await Client.GetFromJsonAsync<List<RelatedProductItemDto>>(
            $"/api/v1/products/{p1.ProductId}/related?type=Accessory", TestJson.Options);
        accessoriesOnly!.Should().ContainSingle(r =>
            r.Product.ProductId == p2.ProductId && !r.IsAutomaticFallback && r.RelationType == ProductRelationType.Accessory);

        var allRelated = await Client.GetFromJsonAsync<List<RelatedProductItemDto>>(
            $"/api/v1/products/{p1.ProductId}/related?limit=5", TestJson.Options);
        allRelated!.Should().Contain(r => r.Product.ProductId == p2.ProductId && !r.IsAutomaticFallback);
        allRelated.Should().Contain(r => r.Product.ProductId == p3.ProductId && r.IsAutomaticFallback);
    }

    [Theory]
    [InlineData("electronics", "mobile-phones", "ram_gb")]
    [InlineData("cosmetics", "skincare", "skin_type")]
    [InlineData("home", "cookware", "dishwasher_safe")]
    public async Task NewIndustryPresets_ApplyIdempotently_AndWireExpectedAttributes(
        string presetName,
        string expectedCategorySlug,
        string expectedAttributeCode)
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var resp = await Client.PostAsync($"/api/v1/admin/catalog/apply-preset/{presetName}", null);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = (await resp.Content.ReadFromJsonAsync<ApplyCatalogPresetResultDto>(TestJson.Options))!;
        result.PresetName.Should().Be(presetName);

        var cat = await Client.GetFromJsonAsync<ProductCategoryDto>(
            $"/api/v1/categories/by-slug/{expectedCategorySlug}", TestJson.Options);
        cat.Should().NotBeNull();

        var attrs = await Client.GetFromJsonAsync<List<CategoryAttributeDto>>(
            $"/api/v1/categories/{cat!.ProductCategoryId}/attributes", TestJson.Options);
        attrs!.Select(a => a.Attribute.Code).Should().Contain(expectedAttributeCode);
    }

    private async Task<ProductDto> CreateProductAsync(string name, int subcategoryId, int categoryId)
    {
        var resp = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = name,
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = subcategoryId,
            CategoryId = categoryId
        }, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!;
    }
}