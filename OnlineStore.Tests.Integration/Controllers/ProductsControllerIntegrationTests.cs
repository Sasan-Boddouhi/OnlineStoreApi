using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Entities;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Shared;
using FluentAssertions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Controllers;

public class ProductsControllerIntegrationTests : ControllerIntegrationTestBase
{
    public ProductsControllerIntegrationTests(IntegrationTestFactory<Program> factory)
        : base(factory) { }

    // ============================================================
    // POST /api/v1/products
    // ============================================================
    [Fact]
    public async Task CreateProduct_Valid_ReturnsCreated()
    {
        // Arrange
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var dto = new CreateProductDto
        {
            Name = "محصول تست",
            Price = 150000,
            SubcategoryId = 1 // Seed این ID را ایجاد می‌کند
        };

        // Act
        var response = await Client.PostAsJsonAsync("/api/v1/products", dto, TestJson.Options);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var product = await response.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);
        product.Should().NotBeNull();
        product!.Name.Should().Be(dto.Name);

        // Check Location header points to created resource
        response.Headers.Location.Should().NotBeNull();
        response.Headers.Location!.AbsolutePath.Should().Contain(product.ProductId.ToString());
    }

    [Fact]
    public async Task CreateProduct_Unauthorized_Returns401()
    {
        var dto = new CreateProductDto
        {
            Name = "محصول بدون احراز",
            Price = 100,
            SubcategoryId = 1
        };

        var response = await Client.PostAsJsonAsync("/api/v1/products", dto, TestJson.Options);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateProduct_InvalidSubcategory_ReturnsBadRequest()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var dto = new CreateProductDto
        {
            Name = "Invalid Sub",
            Price = 10,
            SubcategoryId = 9999
        };

        var response = await Client.PostAsJsonAsync("/api/v1/products", dto, TestJson.Options);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound); // Batch 54 (API-06): unknown subcategory is 404
    }

    [Fact]
    public async Task CreateProduct_EmptyName_ReturnsValidationError()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var dto = new CreateProductDto
        {
            Name = "",
            Price = 10,
            SubcategoryId = 1
        };

        var response = await Client.PostAsJsonAsync("/api/v1/products", dto, TestJson.Options);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity); // ۴۲۲
    }

    // ============================================================
    // GET /api/v1/products
    // ============================================================
    [Fact]
    public async Task GetProducts_ReturnsOk_WithPagination()
    {
        // ابتدا چند محصول اضافه کن
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        for (int i = 1; i <= 3; i++)
        {
            await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
            {
                Name = $"List Product {i}",
                Price = i * 10,
                SubcategoryId = 1
            }, TestJson.Options);
        }

        Client.DefaultRequestHeaders.Authorization = null; // GET anonymous

        var response = await Client.GetAsync("/api/v1/products?pageNumber=1&pageSize=2");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<PagedResult<ProductDto>>(TestJson.Options);
        result.Should().NotBeNull();
        result!.Items.Count().Should().BeLessThanOrEqualTo(2);
        result.TotalCount.Should().BeGreaterThanOrEqualTo(3);
    }

    [Fact]
    public async Task GetProducts_WithInvalidFilter_ReturnsBadRequest()
    {
        var response = await Client.GetAsync("/api/v1/products?filter=invalidField eq 'x'");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ============================================================
    // GET /api/v1/products/{id}
    // ============================================================
    [Fact]
    public async Task GetProduct_ExistingId_ReturnsOk()
    {
        // ابتدا یک محصول اضافه کن
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var createdResponse = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = "Single Product",
            Price = 20,
            SubcategoryId = 1
        }, TestJson.Options);
        var created = await createdResponse.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        Client.DefaultRequestHeaders.Authorization = null;

        var response = await Client.GetAsync($"/api/v1/products/{created!.ProductId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var product = await response.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);
        product!.Name.Should().Be("Single Product");
    }

    [Fact]
    public async Task GetProduct_NonExistingId_ReturnsNotFound()
    {
        var response = await Client.GetAsync("/api/v1/products/99999");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ============================================================
    // PUT /api/v1/products/{id}
    // ============================================================
    [Fact]
    public async Task UpdateProduct_Valid_ReturnsOk()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var createdResponse = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = "Before Update",
            Price = 50,
            SubcategoryId = 1
        }, TestJson.Options);
        var created = await createdResponse.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var updateDto = new UpdateProductDto
        {
            ProductId = created!.ProductId,
            Name = "After Update",
            Price = 75,
            SubcategoryId = 1
        };

        var response = await Client.PutAsJsonAsync($"/api/v1/products/{created.ProductId}", updateDto, TestJson.Options);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await response.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);
        updated!.Name.Should().Be("After Update");
        updated.Price.Should().Be(75);
    }

    [Fact]
    public async Task UpdateProduct_IdMismatch_ReturnsBadRequest()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var updateDto = new UpdateProductDto
        {
            ProductId = 5,
            Name = "x",
            Price = 1,
            SubcategoryId = 1
        };

        var response = await Client.PutAsJsonAsync("/api/v1/products/10", updateDto, TestJson.Options);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateProduct_Unauthorized_Returns401()
    {
        var updateDto = new UpdateProductDto
        {
            ProductId = 1,
            Name = "x",
            Price = 1,
            SubcategoryId = 1
        };
        var response = await Client.PutAsJsonAsync("/api/v1/products/1", updateDto, TestJson.Options);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ============================================================
    // DELETE /api/v1/products/{id}
    // ============================================================
    [Fact]
    public async Task DeleteProduct_Existing_ReturnsNoContent()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var createdResponse = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = "To Delete",
            Price = 1,
            SubcategoryId = 1
        }, TestJson.Options);
        var created = await createdResponse.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var response = await Client.DeleteAsync($"/api/v1/products/{created!.ProductId}");
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Confirm soft‑deleted (با GET)
        Client.DefaultRequestHeaders.Authorization = null;
        var getResponse = await Client.GetAsync($"/api/v1/products/{created.ProductId}");
        getResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteProduct_NonExisting_ReturnsNotFound()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.DeleteAsync("/api/v1/products/99999");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeleteProduct_Unauthorized_Returns401()
    {
        var response = await Client.DeleteAsync("/api/v1/products/1");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ============================================================
    // PUT & DELETE /api/v1/products/{id}/variants/{variantId}
    // ============================================================
    [Fact]
    public async Task UpdateVariant_Valid_ReturnsOk()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        // 1. Create a product
        var prodRes = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = "P-" + Guid.NewGuid().ToString("N"),
            Price = 1000,
            SubcategoryId = 1
        }, TestJson.Options);
        var product = await prodRes.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        // 2. Create a variant
        var createVariantDto = new CreateProductVariantDto
        {
            ProductId = product!.ProductId,
            Name = "Variant Before Update",
            Sku = $"SKU-UPD-{Guid.NewGuid():N}"
        };
        var createRes = await Client.PostAsJsonAsync($"/api/v1/products/{product.ProductId}/variants", createVariantDto, TestJson.Options);
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createRes.Content.ReadFromJsonAsync<ProductVariantDto>(TestJson.Options);

        // 3. Update the variant
        var updateDto = new UpdateProductVariantDto
        {
            Name = "Variant After Update",
            Sku = $"SKU-NEW-{Guid.NewGuid():N}",
            IsActive = true
        };
        var updateRes = await Client.PutAsJsonAsync($"/api/v1/products/{product.ProductId}/variants/{created!.VariantId}", updateDto, TestJson.Options);
        updateRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task DeleteVariant_Valid_ReturnsNoContent()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        // 1. Create a product
        var prodRes = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = "P-" + Guid.NewGuid().ToString("N"),
            Price = 1000,
            SubcategoryId = 1
        }, TestJson.Options);
        var product = await prodRes.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        // 2. Create a variant
        var createVariantDto = new CreateProductVariantDto
        {
            ProductId = product!.ProductId,
            Name = "Variant To Delete",
            Sku = $"SKU-DEL-{Guid.NewGuid():N}"
        };
        var createRes = await Client.PostAsJsonAsync($"/api/v1/products/{product.ProductId}/variants", createVariantDto, TestJson.Options);
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createRes.Content.ReadFromJsonAsync<ProductVariantDto>(TestJson.Options);

        // 3. Delete the variant
        var deleteRes = await Client.DeleteAsync($"/api/v1/products/{product.ProductId}/variants/{created!.VariantId}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task GetAttributes_ValidProduct_ReturnsOkWithList()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        // 1. Create a product
        var prodRes = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = "P-" + Guid.NewGuid().ToString("N"),
            Price = 1000,
            SubcategoryId = 1
        }, TestJson.Options);
        var product = await prodRes.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        // 2. Create an attribute
        var createAttrDto = new CreateProductAttributeDto
        {
            ProductId = product!.ProductId,
            Name = "Color",
            Type = AttributeType.Color
        };
        var attrRes = await Client.PostAsJsonAsync($"/api/v1/products/{product.ProductId}/attributes", createAttrDto, TestJson.Options);
        attrRes.StatusCode.Should().Be(HttpStatusCode.Created);

        // 3. Get attributes (AllowAnonymous)
        Client.DefaultRequestHeaders.Authorization = null;
        var getRes = await Client.GetAsync($"/api/v1/products/{product.ProductId}/attributes");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = await getRes.Content.ReadFromJsonAsync<List<VariantAttributeDto>>(TestJson.Options);
        list.Should().NotBeNull();
        list.Should().HaveCount(1);
        list![0].Name.Should().Be("Color");
    }
}