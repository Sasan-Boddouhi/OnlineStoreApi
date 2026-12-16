using Application.Entities;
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

/// <summary>Phase 16 (Batch 95) — تست‌های درخت دسته‌بندی چندسطحی، اسلاگ سئو، جلوگیری از حلقه و فیلتر زیرشاخه‌ها.</summary>
public class Phase16Batch95NestedCategoriesTests : ControllerIntegrationTestBase
{
    public Phase16Batch95NestedCategoriesTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task NestedCategoryTree_GetBySlug_Returns200WithBreadcrumbs_And404ForMissing()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..8];

        // 1) Create 3-level hierarchy: Tools -> Power Tools -> Cordless Drills
        var rootResp = await Client.PostAsJsonAsync("/api/v1/categories", new CreateProductCategoryDto
        {
            Name = $"ابزارآلات {suffix}",
            Slug = $"tools-{suffix}",
            DisplayOrder = 1,
            MetaTitle = "خرید ابزارآلات"
        }, TestJson.Options);
        rootResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var root = (await rootResp.Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options))!;
        root.Depth.Should().Be(0);
        root.Slug.Should().Be($"tools-{suffix}");
        root.MaterializedPath.Should().Be($"/{root.ProductCategoryId}/");

        var midResp = await Client.PostAsJsonAsync("/api/v1/categories", new CreateProductCategoryDto
        {
            Name = $"ابزار برقی {suffix}",
            ParentCategoryId = root.ProductCategoryId,
            Slug = $"power-tools-{suffix}",
            DisplayOrder = 2
        }, TestJson.Options);
        midResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var mid = (await midResp.Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options))!;
        mid.Depth.Should().Be(1);
        mid.ParentCategoryId.Should().Be(root.ProductCategoryId);
        mid.MaterializedPath.Should().Be($"/{root.ProductCategoryId}/{mid.ProductCategoryId}/");

        var leafResp = await Client.PostAsJsonAsync("/api/v1/categories", new CreateProductCategoryDto
        {
            Name = $"دریل شارژی {suffix}",
            ParentCategoryId = mid.ProductCategoryId,
            Slug = $"cordless-drills-{suffix}",
            DisplayOrder = 1
        }, TestJson.Options);
        leafResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var leaf = (await leafResp.Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options))!;
        leaf.Depth.Should().Be(2);
        leaf.MaterializedPath.Should().Be($"/{root.ProductCategoryId}/{mid.ProductCategoryId}/{leaf.ProductCategoryId}/");

        // 2) Public GET by-slug returns full 3-level breadcrumbs
        Client.DefaultRequestHeaders.Authorization = null;
        var bySlugResp = await Client.GetAsync($"/api/v1/categories/by-slug/cordless-drills-{suffix}");
        bySlugResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = (await bySlugResp.Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options))!;
        fetched.ProductCategoryId.Should().Be(leaf.ProductCategoryId);
        fetched.Breadcrumbs.Select(b => b.CategoryId).Should().ContainInOrder(
            root.ProductCategoryId, mid.ProductCategoryId, leaf.ProductCategoryId);

        // Missing slug returns 404 from controller (NOT ROUTE_NOT_FOUND)
        var missingResp = await Client.GetAsync("/api/v1/categories/by-slug/does-not-exist-b95");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await missingResp.Content.ReadAsStringAsync()).Should().NotContain("ROUTE_NOT_FOUND");

        // 3) GET /api/v1/categories/tree returns nested Children recursively
        var tree = await Client.GetFromJsonAsync<List<CategoryTreeDto>>("/api/v1/categories/tree", TestJson.Options);
        var rootNode = tree!.Single(c => c.CategoryId == root.ProductCategoryId);
        rootNode.Children.Should().ContainSingle(c => c.CategoryId == mid.ProductCategoryId);
        rootNode.Children[0].Children.Should().ContainSingle(c => c.CategoryId == leaf.ProductCategoryId);
    }

    [Fact]
    public async Task ReparentCategory_PreventsCycles_CascadesPaths_AndBlocksDeleteWithChildren()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var a = await CreateCategoryAsync($"A-{suffix}", null);
        var b = await CreateCategoryAsync($"B-{suffix}", a.ProductCategoryId);
        var c = await CreateCategoryAsync($"C-{suffix}", b.ProductCategoryId);
        var d = await CreateCategoryAsync($"D-{suffix}", null);

        // Self-parent rejected
        var selfResp = await Client.PutAsJsonAsync($"/api/v1/categories/{a.ProductCategoryId}", new UpdateProductCategoryDto
        {
            ProductCategoryId = a.ProductCategoryId,
            Name = a.Name,
            ParentCategoryId = a.ProductCategoryId
        }, TestJson.Options);
        selfResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await selfResp.Content.ReadAsStringAsync()).Should().Contain("CATEGORY_CYCLE_DETECTED");

        // Cycle (A -> C) rejected
        var cycleResp = await Client.PutAsJsonAsync($"/api/v1/categories/{a.ProductCategoryId}", new UpdateProductCategoryDto
        {
            ProductCategoryId = a.ProductCategoryId,
            Name = a.Name,
            ParentCategoryId = c.ProductCategoryId
        }, TestJson.Options);
        cycleResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await cycleResp.Content.ReadAsStringAsync()).Should().Contain("CATEGORY_CYCLE_DETECTED");

        // Delete parent with active child blocked (409)
        var delResp = await Client.DeleteAsync($"/api/v1/categories/{a.ProductCategoryId}");
        delResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await delResp.Content.ReadAsStringAsync()).Should().Contain("CATEGORY_HAS_CHILDREN");

        // Valid reparent: move B (with child C) under D -> paths cascade for both B and C!
        var moveResp = await Client.PutAsJsonAsync($"/api/v1/categories/{b.ProductCategoryId}", new UpdateProductCategoryDto
        {
            ProductCategoryId = b.ProductCategoryId,
            Name = b.Name,
            ParentCategoryId = d.ProductCategoryId
        }, TestJson.Options);
        moveResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var cAfterMove = await Client.GetFromJsonAsync<ProductCategoryDto>($"/api/v1/categories/{c.ProductCategoryId}", TestJson.Options);
        cAfterMove!.Depth.Should().Be(2);
        cAfterMove.MaterializedPath.Should().Be($"/{d.ProductCategoryId}/{b.ProductCategoryId}/{c.ProductCategoryId}/");
        cAfterMove.Breadcrumbs.Select(x => x.CategoryId).Should().ContainInOrder(
            d.ProductCategoryId, b.ProductCategoryId, c.ProductCategoryId);
    }

    [Fact]
    public async Task FilterProductsByAncestorCategory_IncludesDescendantProducts_WithCategoryPath()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var clothing = await CreateCategoryAsync($"پوشاک-{suffix}", null);
        var mens = await CreateCategoryAsync($"مردانه-{suffix}", clothing.ProductCategoryId);
        var tshirts = await CreateCategoryAsync($"تیشرت-{suffix}", mens.ProductCategoryId);

        // Create subcategory under leaf (keeping backwards compatibility)
        var subResp = await Client.PostAsJsonAsync("/api/v1/subcategories", new CreateProductSubcategoryDto
        {
            SubcategoryName = $"تیشرت نخی {suffix}",
            CategoryId = tshirts.ProductCategoryId
        }, TestJson.Options);
        subResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var sub = (await subResp.Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options))!;

        var prodResp = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"تیشرت یقه گرد {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub.SubcategoryId,
            CategoryId = tshirts.ProductCategoryId
        }, TestJson.Options);
        prodResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdProd = (await prodResp.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!;
        createdProd.CategoryId.Should().Be(tshirts.ProductCategoryId);
        createdProd.CategoryPath.Select(b => b.CategoryId).Should().ContainInOrder(
            clothing.ProductCategoryId, mens.ProductCategoryId, tshirts.ProductCategoryId);

        // Querying by ROOT ancestor category (پوشاک) returns the leaf product!
        Client.DefaultRequestHeaders.Authorization = null;
        var listResp = await Client.GetFromJsonAsync<PagedResult<ProductDto>>(
            $"/api/v1/products?categoryId={clothing.ProductCategoryId}",
            TestJson.Options);
        listResp!.Items.Should().ContainSingle(p => p.ProductId == createdProd.ProductId);
        listResp.Items[0].CategoryPath.Select(b => b.CategoryId).Should().ContainInOrder(
            clothing.ProductCategoryId, mens.ProductCategoryId, tshirts.ProductCategoryId);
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