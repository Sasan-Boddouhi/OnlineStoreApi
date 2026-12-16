using Application.Entities;
using BusinessLogic.DTOs.Catalog;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using FluentAssertions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 16 (Batch 96) — تست‌های قالب ویژگی‌های دسته‌بندی، ارث‌بری در درخت، مشخصات فنی محصول و پریست‌های صنفی.</summary>
public class Phase16Batch96AttributeTemplatesTests : ControllerIntegrationTestBase
{
    public Phase16Batch96AttributeTemplatesTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GetAttributes_Anonymous_Returns200()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var resp = await Client.GetAsync("/api/v1/attributes");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AttributeCrud_CategoryInheritance_AndProductSpecs_EndToEnd()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // 1) Create attributes of various types (Select, Number, Boolean, MultiSelect)
        var materialAttr = await CreateAttributeAsync(new CreateAttributeDefinitionDto
        {
            Code = $"mat_{suffix}",
            DisplayName = "جنس بدنه",
            DataType = AttributeDataType.Select,
            IsFilterable = true,
            Options = new()
            {
                new() { Value = "steel", DisplayLabel = "فولاد" },
                new() { Value = "abs", DisplayLabel = "پلیمر ABS" }
            }
        });

        var powerAttr = await CreateAttributeAsync(new CreateAttributeDefinitionDto
        {
            Code = $"pwr_{suffix}",
            DisplayName = "توان خروجی",
            DataType = AttributeDataType.Number,
            Unit = "وات",
            IsFilterable = true
        });

        var brushlessAttr = await CreateAttributeAsync(new CreateAttributeDefinitionDto
        {
            Code = $"brs_{suffix}",
            DisplayName = "موتور براشلس",
            DataType = AttributeDataType.Boolean,
            IsFilterable = true
        });

        var usageAttr = await CreateAttributeAsync(new CreateAttributeDefinitionDto
        {
            Code = $"use_{suffix}",
            DisplayName = "کاربرد",
            DataType = AttributeDataType.MultiSelect,
            Options = new()
            {
                new() { Value = "wood", DisplayLabel = "چوب" },
                new() { Value = "metal", DisplayLabel = "فلز" }
            }
        });

        // 2) Create 2-level category hierarchy and assign attributes on parent with InheritToChildren = true
        var parentCat = await CreateCategoryAsync($"Parent-B96-{suffix}", null);
        var childCat = await CreateCategoryAsync($"Child-B96-{suffix}", parentCat.ProductCategoryId);

        var map1 = await Client.PostAsJsonAsync($"/api/v1/categories/{parentCat.ProductCategoryId}/attributes", new AssignCategoryAttributeDto
        {
            AttributeDefinitionId = materialAttr.AttributeDefinitionId,
            IsRequired = true,
            InheritToChildren = true,
            DisplayOrder = 1
        }, TestJson.Options);
        map1.StatusCode.Should().Be(HttpStatusCode.OK);

        var map2 = await Client.PostAsJsonAsync($"/api/v1/categories/{parentCat.ProductCategoryId}/attributes", new AssignCategoryAttributeDto
        {
            AttributeDefinitionId = powerAttr.AttributeDefinitionId,
            IsRequired = false,
            InheritToChildren = false,
            DisplayOrder = 2
        }, TestJson.Options);
        map2.StatusCode.Should().Be(HttpStatusCode.OK);

        // Child inherits materialAttr (InheritToChildren = true) but NOT powerAttr (InheritToChildren = false)
        Client.DefaultRequestHeaders.Authorization = null;
        var inherited = await Client.GetFromJsonAsync<List<CategoryAttributeDto>>(
            $"/api/v1/categories/{childCat.ProductCategoryId}/attributes?includeInherited=true",
            TestJson.Options);
        inherited!.Should().ContainSingle(a =>
            a.Attribute.AttributeDefinitionId == materialAttr.AttributeDefinitionId
            && a.IsInherited
            && a.SourceCategoryId == parentCat.ProductCategoryId
            && a.IsRequired);
        inherited.Should().NotContain(a => a.Attribute.AttributeDefinitionId == powerAttr.AttributeDefinitionId);

        // 3) Create a product and set full structured specs (including fractional NumberValue and MultiSelect!)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var subResp = await Client.PostAsJsonAsync("/api/v1/subcategories", new CreateProductSubcategoryDto
        {
            SubcategoryName = $"Sub-B96-{suffix}",
            CategoryId = childCat.ProductCategoryId
        }, TestJson.Options);
        var sub = (await subResp.Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options))!;

        var prodResp = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"دریل تستی {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub.SubcategoryId,
            CategoryId = childCat.ProductCategoryId
        }, TestJson.Options);
        var prod = (await prodResp.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!;

        var setSpecsResp = await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/specs", new SetProductSpecsDto
        {
            Specs = new()
            {
                new() { AttributeDefinitionId = materialAttr.AttributeDefinitionId, AttributeOptionId = materialAttr.Options[0].AttributeOptionId },
                new() { AttributeDefinitionId = powerAttr.AttributeDefinitionId, NumberValue = 750.5m },
                new() { AttributeDefinitionId = brushlessAttr.AttributeDefinitionId, BoolValue = true },
                new() { AttributeDefinitionId = usageAttr.AttributeDefinitionId, AttributeOptionId = usageAttr.Options[0].AttributeOptionId },
                new() { AttributeDefinitionId = usageAttr.AttributeDefinitionId, AttributeOptionId = usageAttr.Options[1].AttributeOptionId }
            }
        }, TestJson.Options);
        setSpecsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var savedSpecs = (await setSpecsResp.Content.ReadFromJsonAsync<List<ProductSpecValueDto>>(TestJson.Options))!;
        savedSpecs.Should().HaveCount(5);
        savedSpecs.Single(s => s.Code == powerAttr.Code).NumberValue.Should().Be(750.5m);
        savedSpecs.Single(s => s.Code == brushlessAttr.Code).BoolValue.Should().BeTrue();
        savedSpecs.Where(s => s.Code == usageAttr.Code).Select(s => s.OptionValue)
            .Should().BeEquivalentTo(new[] { "wood", "metal" });

        // Invalid spec (missing option on Select attribute) returns 422
        var badSpecResp = await Client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/specs", new SetProductSpecsDto
        {
            Specs = new()
            {
                new() { AttributeDefinitionId = materialAttr.AttributeDefinitionId, TextValue = "raw" }
            }
        }, TestJson.Options);
        badSpecResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task ApplyCatalogPresets_ClothingAndTools_AreIdempotent_AndWireTreeInheritance()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // 1) Apply Clothing preset
        var clothingResp = await Client.PostAsync("/api/v1/admin/catalog/apply-preset/clothing", null);
        clothingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var clothing = (await clothingResp.Content.ReadFromJsonAsync<ApplyCatalogPresetResultDto>(TestJson.Options))!;
        clothing.PresetName.Should().Be("clothing");
        clothing.CategoriesCreated.Should().BeGreaterThan(0);
        clothing.AttributesCreated.Should().BeGreaterThan(0);
        clothing.OptionsCreated.Should().BeGreaterThan(0);
        clothing.CategoryMappingsCreated.Should().BeGreaterThan(0);

        // Re-applying is strictly idempotent
        var clothingReplay = await (await Client.PostAsync("/api/v1/admin/catalog/apply-preset/clothing", null))
            .Content.ReadFromJsonAsync<ApplyCatalogPresetResultDto>(TestJson.Options);
        clothingReplay!.CategoriesCreated.Should().Be(0);
        clothingReplay.AttributesCreated.Should().Be(0);
        clothingReplay.OptionsCreated.Should().Be(0);
        clothingReplay.CategoryMappingsCreated.Should().Be(0);

        // Leaf clothing category (tshirts-polos) inherits color, size, fabric, fit, season, gender
        var tshirtsCat = await Client.GetFromJsonAsync<ProductCategoryDto>("/api/v1/categories/by-slug/tshirts-polos", TestJson.Options);
        var tshirtAttrs = await Client.GetFromJsonAsync<List<CategoryAttributeDto>>(
            $"/api/v1/categories/{tshirtsCat!.ProductCategoryId}/attributes",
            TestJson.Options);
        tshirtAttrs!.Select(a => a.Attribute.Code).Should().Contain(new[] { "color", "size", "fabric", "fit", "season", "gender" });

        // 2) Apply Tools preset
        var toolsResp = await Client.PostAsync("/api/v1/admin/catalog/apply-preset/tools", null);
        toolsResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Leaf tools category (drills-drivers) inherits from tools + power-tools AND has its own drill attributes!
        var drillsCat = await Client.GetFromJsonAsync<ProductCategoryDto>("/api/v1/categories/by-slug/drills-drivers", TestJson.Options);
        var drillAttrs = await Client.GetFromJsonAsync<List<CategoryAttributeDto>>(
            $"/api/v1/categories/{drillsCat!.ProductCategoryId}/attributes",
            TestJson.Options);
        drillAttrs!.Select(a => a.Attribute.Code).Should().Contain(new[]
        {
            "power_source", "warranty_months", "wattage", "voltage", "brushless", "torque_nm", "chuck_size_mm"
        });

        // 3) Unknown preset returns 400
        var unknownResp = await Client.PostAsync("/api/v1/admin/catalog/apply-preset/spaceships", null);
        unknownResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await unknownResp.Content.ReadAsStringAsync()).Should().Contain("UNKNOWN_CATALOG_PRESET");
    }

    private async Task<AttributeDefinitionDto> CreateAttributeAsync(CreateAttributeDefinitionDto dto)
    {
        var resp = await Client.PostAsJsonAsync("/api/v1/attributes", dto, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<AttributeDefinitionDto>(TestJson.Options))!;
    }

    private async Task<ProductCategoryDto> CreateCategoryAsync(string name, int? parentId)
    {
        var resp = await Client.PostAsJsonAsync("/api/v1/categories", new CreateProductCategoryDto
        {
            Name = name,
            ParentCategoryId = parentId
        }, TestJson.Options);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options))!;
    }
}