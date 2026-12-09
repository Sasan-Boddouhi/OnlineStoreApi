using System.Net;
using System.Text.Json;
using Application.Entities;
using BusinessLogic.DTOs.Product;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Contract;

/// <summary>
/// Batch 61 (S3، S9، PM-02): محصول دیگر قیمت/بارکد/تصویر/تاریخ انقضا ندارد؛ فهرست و جزئیات
/// <c>minPrice</c>/<c>inStock</c>/<c>sellerCount</c>/<c>primaryImageUrl</c>/<c>slug</c> را برمی‌گردانند
/// و مسیر <c>GET products/by-slug/{slug}</c> اضافه شده است.
/// </summary>
public class Phase15Batch61ProductTests : ControllerIntegrationTestBase
{
    public Phase15Batch61ProductTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private AppDbContext Db => GetService<AppDbContext>();
    private IProductService ProductService => GetService<IProductService>();

    [Fact]
    public async Task ProductDetail_ReturnsListPriceStockSellerCountAndPrimaryImage()
    {
        var (productId, slug) = await SeedProductWithListingsAsync();

        Client.DefaultRequestHeaders.Authorization = null;
        var response = await Client.GetAsync($"/api/v1/products/{productId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;

        root.GetProperty("slug").GetString().Should().Be(slug);
        root.GetProperty("minPrice").GetDecimal().Should().Be(120_000);
        root.GetProperty("sellerCount").GetInt32().Should().Be(2);
        root.GetProperty("inStock").GetBoolean().Should().BeTrue();
        root.GetProperty("primaryImageUrl").GetString().Should().Be("https://cdn.test/b61-primary.jpg");

        root.TryGetProperty("price", out _).Should().BeFalse("قیمت روی محصول نیست");
        root.TryGetProperty("barcode", out _).Should().BeFalse("بارکد روی واریانت است");
        root.TryGetProperty("imageUrl", out _).Should().BeFalse("تصویر شاخص از گالری می‌آید");
        root.TryGetProperty("expirationDate", out _).Should().BeFalse();
    }

    [Fact]
    public async Task GetProductBySlug_ReturnsTheProduct_AndUnknownSlugIs404()
    {
        var (productId, slug) = await SeedProductWithListingsAsync();

        Client.DefaultRequestHeaders.Authorization = null;
        var found = await Client.GetAsync($"/api/v1/products/by-slug/{slug}");
        found.StatusCode.Should().Be(HttpStatusCode.OK, await found.Content.ReadAsStringAsync());
        using (var json = JsonDocument.Parse(await found.Content.ReadAsStringAsync()))
            json.RootElement.GetProperty("productId").GetInt32().Should().Be(productId);

        var missing = await Client.GetAsync($"/api/v1/products/by-slug/no-such-product-{Guid.NewGuid():N}");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateProduct_GeneratesAUniqueSlugFromTheName()
    {
        var first = await ProductService.CreateAsync(new CreateProductDto
        {
            Name = $"B61 Product {Guid.NewGuid():N}",
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece
        });

        var second = await ProductService.CreateAsync(new CreateProductDto
        {
            Name = first.Name.Replace(' ', '-'),
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece
        });

        first.Slug.Should().NotBeNullOrWhiteSpace();
        second.Slug.Should().Be(first.Slug + "-2", "two names may slugify to the same value");
    }

    [Fact]
    public async Task CreatedProduct_DoesNotCarryThePrimaryImageIntoTheProductBody()
    {
        var product = await ProductService.CreateAsync(new CreateProductDto
        {
            Name = $"B61 NoImage {Guid.NewGuid():N}",
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece
        });

        Client.DefaultRequestHeaders.Authorization = null;
        var response = await Client.GetAsync($"/api/v1/products/{product.ProductId}");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        json.RootElement.GetProperty("minPrice").ValueKind.Should().Be(JsonValueKind.Null);
        json.RootElement.GetProperty("inStock").GetBoolean().Should().BeFalse();
        json.RootElement.GetProperty("sellerCount").GetInt32().Should().Be(0);
        json.RootElement.GetProperty("primaryImageUrl").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private async Task<(int ProductId, string Slug)> SeedProductWithListingsAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var slug = $"b61-{suffix}";
        var warehouseId = await Db.Warehouse.Where(w => w.SellerId == null).Select(w => w.WarehouseId).FirstAsync();

        var product = new Product
        {
            Name = $"B61 Product {suffix}",
            Slug = slug,
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        Db.Product.Add(product);
        await Db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        Db.ProductVariant.Add(variant);
        await Db.SaveChangesAsync();

        foreach (var (price, quantity) in new[] { (150_000m, 3m), (120_000m, 5m) })
        {
            var seller = await CreateSellerAsync();

            var listing = new SellerProduct
            {
                SellerId = seller.SellerId,
                VariantId = variant.VariantId,
                Price = price,
                Status = SellerProductStatus.Active
            };
            Db.SellerProduct.Add(listing);
            await Db.SaveChangesAsync();

            Db.Inventory.Add(new Inventory(listing.ListingId, warehouseId, quantity));
            await Db.SaveChangesAsync();
        }

        Db.ProductImage.Add(new ProductImage
        {
            ProductId = product.ProductId,
            Url = "https://cdn.test/b61-secondary.jpg",
            SortOrder = 1,
            IsPrimary = false
        });
        Db.ProductImage.Add(new ProductImage
        {
            ProductId = product.ProductId,
            Url = "https://cdn.test/b61-primary.jpg",
            SortOrder = 2,
            IsPrimary = true
        });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        return (product.ProductId, slug);
    }

    private async Task<Seller> CreateSellerAsync()
    {
        var user = new User
        {
            FirstName = "B61",
            LastName = "Seller",
            PhoneNumber = "09" + Guid.NewGuid().ToString("N")[..9],
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            UserType = UserType.Customer,
            IsActive = true
        };
        Db.User.Add(user);
        await Db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = user.UserId,
            StoreName = $"B61Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        Db.Seller.Add(seller);
        await Db.SaveChangesAsync();
        return seller;
    }
}