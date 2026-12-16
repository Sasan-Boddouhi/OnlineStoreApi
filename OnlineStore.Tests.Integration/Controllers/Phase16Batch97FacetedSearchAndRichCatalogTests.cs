using Application.Entities;
using BusinessLogic.DTOs.Brand;
using BusinessLogic.DTOs.Catalog;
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

/// <summary>Phase 16 (Batch 97) — تست‌های فیلتر چندبُعدی (Facets)، نرمال‌سازی فارسی، محتوای غنی محصول، ابعاد واریانت و قیمت تخفیف‌خورده.</summary>
public class Phase16Batch97FacetedSearchAndRichCatalogTests : ControllerIntegrationTestBase
{
    public Phase16Batch97FacetedSearchAndRichCatalogTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GetProductFacets_Anonymous_Returns200()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var resp = await Client.GetAsync("/api/v1/products/facets");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task FacetedSearch_RichContent_CompareAtPricing_PersianSearch_AndSorts_EndToEnd()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();

        // 1) Category + Subcategory + Brand
        var cat = await CreateCategoryAsync($"ابزار-B97-{suffix}");
        var subResp = await Client.PostAsJsonAsync("/api/v1/subcategories", new CreateProductSubcategoryDto
        {
            SubcategoryName = $"دریل-B97-{suffix}",
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options);
        var sub = (await subResp.Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options))!;

        var brandResp = await Client.PostAsJsonAsync("/api/v1/brands", new CreateBrandDto
        {
            Name = $"BrandB97-{suffix}",
            Slug = $"brand-b97-{suffix}",
            IsActive = true
        }, TestJson.Options);
        brandResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var brand = (await brandResp.Content.ReadFromJsonAsync<BrandDto>(TestJson.Options))!;

        // 2) Filterable Attributes (Select + Number + Boolean)
        var typeAttr = await CreateAttributeAsync(new CreateAttributeDefinitionDto
        {
            Code = $"type_{suffix}",
            DisplayName = "نوع تغذیه",
            DataType = AttributeDataType.Select,
            IsFilterable = true,
            Options = new()
            {
                new() { Value = "cordless", DisplayLabel = "شارژی" },
                new() { Value = "corded", DisplayLabel = "برقی" }
            }
        });
        var wattAttr = await CreateAttributeAsync(new CreateAttributeDefinitionDto
        {
            Code = $"watt_{suffix}",
            DisplayName = "توان",
            DataType = AttributeDataType.Number,
            Unit = "وات",
            IsFilterable = true
        });
        var brushlessAttr = await CreateAttributeAsync(new CreateAttributeDefinitionDto
        {
            Code = $"brs_{suffix}",
            DisplayName = "براشلس",
            DataType = AttributeDataType.Boolean,
            IsFilterable = true
        });

        // 3) Product A: دریل شارژی کیت — cheaper & ON SALE (500k vs 800k = 38% off), cordless, 650W, brushless=true
        var prodAResp = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"دریل شارژی کیت {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub.SubcategoryId,
            CategoryId = cat.ProductCategoryId,
            BrandId = brand.BrandId,
            ShortDescription = "دریل حرفه‌ای با باتری لیتیومی",
            FullDescription = "<p>مشخصات کامل دریل شارژی صنعتی</p>",
            MetaTitle = "خرید دریل شارژی",
            SizeGuideOrSpecJson = "{\"box\":\"BMC\"}"
        }, TestJson.Options);
        prodAResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var prodA = (await prodAResp.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!;
        prodA.ShortDescription.Should().Be("دریل حرفه‌ای با باتری لیتیومی");
        prodA.SizeGuideOrSpecJson.Should().Be("{\"box\":\"BMC\"}");

        var varAResp = await Client.PostAsJsonAsync($"/api/v1/products/{prodA.ProductId}/variants", new CreateProductVariantDto
        {
            ProductId = prodA.ProductId,
            Name = "مدل ۱۸ ولت",
            Sku = $"DRL-A-{suffix}",
            WeightGrams = 1450,
            LengthCm = 24.5m,
            WidthCm = 8.2m,
            HeightCm = 21.0m
        }, TestJson.Options);
        var varABody = await varAResp.Content.ReadAsStringAsync();
        varAResp.StatusCode.Should().Be(HttpStatusCode.Created, because: varABody);
        var varA = (await varAResp.Content.ReadFromJsonAsync<ProductVariantDto>(TestJson.Options))!;
        varA.WeightGrams.Should().Be(1450);
        varA.LengthCm.Should().Be(24.5m);

        var offerAResp = await Client.PutAsJsonAsync(
            $"/api/v1/products/{prodA.ProductId}/variants/{varA.VariantId}/offer",
            new UpsertStoreOfferDto
            {
                Price = 500_000m,
                CompareAtPrice = 800_000m,
                AddedQuantity = 5m
            }, TestJson.Options);
        offerAResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var offerA = (await offerAResp.Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options))!;
        offerA.DiscountPercent.Should().Be(38);

        await Client.PutAsJsonAsync($"/api/v1/products/{prodA.ProductId}/specs", new SetProductSpecsDto
        {
            Specs = new()
            {
                new() { AttributeDefinitionId = typeAttr.AttributeDefinitionId, AttributeOptionId = typeAttr.Options.Single(o => o.Value == "cordless").AttributeOptionId },
                new() { AttributeDefinitionId = wattAttr.AttributeDefinitionId, NumberValue = 650m },
                new() { AttributeDefinitionId = brushlessAttr.AttributeDefinitionId, BoolValue = true }
            }
        }, TestJson.Options);

        // 4) Product B: دریل برقی — more expensive, NOT on sale (1_500_000), corded, 1200W, brushless=false
        var prodBResp = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"دریل برقی سنگین {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub.SubcategoryId,
            CategoryId = cat.ProductCategoryId,
            BrandId = brand.BrandId
        }, TestJson.Options);
        var prodB = (await prodBResp.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!;
        var varBId = prodB.Variants.First().VariantId;

        var offerBResp = await Client.PutAsJsonAsync(
            $"/api/v1/products/{prodB.ProductId}/variants/{varBId}/offer",
            new UpsertStoreOfferDto
            {
                Price = 1_500_000m,
                AddedQuantity = 3m
            }, TestJson.Options);
        offerBResp.StatusCode.Should().Be(HttpStatusCode.OK);

        await Client.PutAsJsonAsync($"/api/v1/products/{prodB.ProductId}/specs", new SetProductSpecsDto
        {
            Specs = new()
            {
                new() { AttributeDefinitionId = typeAttr.AttributeDefinitionId, AttributeOptionId = typeAttr.Options.Single(o => o.Value == "corded").AttributeOptionId },
                new() { AttributeDefinitionId = wattAttr.AttributeDefinitionId, NumberValue = 1200m },
                new() { AttributeDefinitionId = brushlessAttr.AttributeDefinitionId, BoolValue = false }
            }
        }, TestJson.Options);

        // 5) Public queries — Persian normalization (Arabic ي and ك in search query!)
        Client.DefaultRequestHeaders.Authorization = null;
        var arabicSearch = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&q={Uri.EscapeDataString("شارژي كيت")}",
            TestJson.Options);
        arabicSearch!.Items.Should().ContainSingle(p => p.ProductId == prodA.ProductId);

        // 6) Price range + HasDiscount filters
        var discounted = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&hasDiscount=true",
            TestJson.Options);
        discounted!.Items.Should().ContainSingle(p => p.ProductId == prodA.ProductId);
        discounted.Items[0].MinCompareAtPrice.Should().Be(800_000m);
        discounted.Items[0].MaxDiscountPercent.Should().Be(38);
        discounted.Items[0].Specs.Should().HaveCount(3);

        var expensive = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&minPrice=1000000&maxPrice=2000000",
            TestJson.Options);
        expensive!.Items.Should().ContainSingle(p => p.ProductId == prodB.ProductId);

        // 7) Attrs filter (select + numeric range + boolean)
        var byAttrs = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&attrs={Uri.EscapeDataString($"type_{suffix}:cordless;watt_{suffix}:500..800;brs_{suffix}:true")}",
            TestJson.Options);
        byAttrs!.Items.Should().ContainSingle(p => p.ProductId == prodA.ProductId);

        // 8) Sorting: price_asc, price_desc, discount
        var asc = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&sort=price_asc", TestJson.Options);
        asc!.Items.Select(p => p.ProductId).Should().ContainInOrder(prodA.ProductId, prodB.ProductId);

        var desc = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&sort=price_desc", TestJson.Options);
        desc!.Items.Select(p => p.ProductId).Should().ContainInOrder(prodB.ProductId, prodA.ProductId);

        var byDiscount = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={cat.ProductCategoryId}&sort=discount", TestJson.Options);
        byDiscount!.Items.Select(p => p.ProductId).Should().ContainInOrder(prodA.ProductId, prodB.ProductId);

        // 9) Facets endpoint returns exact price bounds, brands, and filterable attribute buckets
        var facets = await Client.GetFromJsonAsync<ProductFacetsDto>(
            $"/api/v1/products/facets?categoryId={cat.ProductCategoryId}", TestJson.Options);
        facets.Should().NotBeNull();
        facets!.TotalMatchingProducts.Should().Be(2);
        facets.MinPrice.Should().Be(500_000m);
        facets.MaxPrice.Should().Be(1_500_000m);
        facets.InStockCount.Should().Be(2);
        facets.OnSaleCount.Should().Be(1);
        facets.Brands.Should().ContainSingle(b => b.BrandId == brand.BrandId && b.Count == 2);

        var typeFacet = facets.Attributes.Single(a => a.Code == typeAttr.Code);
        typeFacet.Options.Should().HaveCount(2);
        typeFacet.Options.Should().Contain(o => o.Value == "cordless" && o.Count == 1);
        typeFacet.Options.Should().Contain(o => o.Value == "corded" && o.Count == 1);

        var wattFacet = facets.Attributes.Single(a => a.Code == wattAttr.Code);
        wattFacet.MinNumber.Should().Be(650m);
        wattFacet.MaxNumber.Should().Be(1200m);

        var brsFacet = facets.Attributes.Single(a => a.Code == brushlessAttr.Code);
        brsFacet.TrueCount.Should().Be(1);
        brsFacet.FalseCount.Should().Be(1);
    }

    private async Task<ProductCategoryDto> CreateCategoryAsync(string name)
    {
        var resp = await Client.PostAsJsonAsync("/api/v1/categories", new CreateProductCategoryDto { Name = name }, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options))!;
    }

    private async Task<AttributeDefinitionDto> CreateAttributeAsync(CreateAttributeDefinitionDto dto)
    {
        var resp = await Client.PostAsJsonAsync("/api/v1/attributes", dto, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<AttributeDefinitionDto>(TestJson.Options))!;
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        var db = GetService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var province = new Province { ProvinceName = $"Prov-B97-{suffix}" };
        db.Province.Add(province);
        await db.SaveChangesAsync();
        var city = new City { CityName = $"City-B97-{suffix}", ProvinceId = province.ProvinceId };
        db.City.Add(city);
        await db.SaveChangesAsync();
        var owner = await db.User.FirstAsync();
        var addr = new Address
        {
            CityId = city.CityId,
            StreetAddress = "خیابان انقلاب",
            Plaque = "1",
            Unit = "1",
            PostalCode = "1234567890",
            RecipientFirstName = "انبار",
            RecipientLastName = "اصلی",
            UserId = owner.UserId
        };
        db.Address.Add(addr);
        await db.SaveChangesAsync();
        db.Warehouse.Add(new Warehouse { Name = $"Platform-B97-{suffix}", AddressId = addr.AddressId, SellerId = null });
        await db.SaveChangesAsync();
    }
}