using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Entities;
using BusinessLogic.DTOs.Media;
using DataLayer.Context;
using FluentAssertions;
using Online_Store_Application.Controllers;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Controllers;

public class ProductImagesControllerIntegrationTests : ControllerIntegrationTestBase
{
    public ProductImagesControllerIntegrationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private async Task<Product> CreateProductAsync()
    {
        var db = GetService<AppDbContext>();
        var prod = new Product
        {
            Name = "P-" + Guid.NewGuid().ToString("N")[..8],
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece
        };
        db.Product.Add(prod);
        await db.SaveChangesAsync();
        return prod;
    }

    [Fact]
    public async Task Get_AllowAnonymous_ReturnsOk()
    {
        var prod = await CreateProductAsync();
        var db = GetService<AppDbContext>();
        var img = new ProductImage
        {
            ProductId = prod.ProductId,
            Url = "https://cdn.example.test/list-item.jpg",
            Alt = "Main photo",
            IsPrimary = true
        };
        db.ProductImage.Add(img);
        await db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = null;

        var response = await Client.GetAsync($"/api/v1/products/{prod.ProductId}/images");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var items = await response.Content.ReadFromJsonAsync<List<ProductImageDto>>(TestJson.Options);
        items.Should().NotBeNull();
        items!.Should().ContainSingle(i =>
            i.ProductImageId == img.ProductImageId &&
            i.ProductId == prod.ProductId &&
            i.Url == img.Url &&
            i.Alt == "Main photo" &&
            i.IsPrimary);
    }

    [Fact]
    public async Task AddByUrl_Admin_ReturnsCreated()
    {
        var prod = await CreateProductAsync();
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var request = new AddProductImageUrlRequest
        {
            Url = "https://cdn.example.test/img1.jpg",
            Alt = "Image 1",
            IsPrimary = true
        };

        var response = await Client.PostAsJsonAsync($"/api/v1/products/{prod.ProductId}/images/url", request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<ProductImageDto>(TestJson.Options);
        created.Should().NotBeNull();
        created!.ProductImageId.Should().BeGreaterThan(0);
        created.ProductId.Should().Be(prod.ProductId);
        created.Url.Should().Be(request.Url);
        created.Alt.Should().Be("Image 1");
        created.IsPrimary.Should().BeTrue();
    }

    [Fact]
    public async Task AddByUrl_Unauthorized_Returns401()
    {
        var prod = await CreateProductAsync();
        Client.DefaultRequestHeaders.Authorization = null;

        var request = new AddProductImageUrlRequest
        {
            Url = "https://cdn.example.test/img1.jpg",
            Alt = "Image 1"
        };

        var response = await Client.PostAsJsonAsync($"/api/v1/products/{prod.ProductId}/images/url", request);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("UNAUTHENTICATED");
    }

    [Fact]
    public async Task Delete_Admin_ReturnsNoContent()
    {
        var prod = await CreateProductAsync();
        var db = GetService<AppDbContext>();
        var img = new ProductImage
        {
            ProductId = prod.ProductId,
            Url = "https://example.com/del.jpg",
            IsPrimary = true
        };
        db.ProductImage.Add(img);
        await db.SaveChangesAsync();

        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.DeleteAsync($"/api/v1/products/{prod.ProductId}/images/{img.ProductImageId}");
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var remaining = await Client.GetFromJsonAsync<List<ProductImageDto>>($"/api/v1/products/{prod.ProductId}/images", TestJson.Options);
        remaining.Should().NotBeNull();
        remaining!.Should().NotContain(i => i.ProductImageId == img.ProductImageId);
    }
}
