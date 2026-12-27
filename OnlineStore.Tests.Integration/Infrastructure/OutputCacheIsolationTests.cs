using Application.Entities;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Brand;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Infrastructure;

/// <summary>
/// F-04: رفتار کش خروجی با pipeline واقعی (کش روشن).
/// سیاست پایهٔ سراسری هر GET بی‌توکن را بر اساس URL کش می‌کرد و هدر X-Cart-Session را نمی‌دید؛
/// پس مهمان دوم سبد مهمان اول را می‌گرفت.
/// </summary>
public sealed class OutputCacheIsolationTests : IClassFixture<OutputCacheEnabledFactory>, IAsyncLifetime
{
    private const string SessionHeader = "X-Cart-Session";

    private readonly OutputCacheEnabledFactory _factory;

    public OutputCacheIsolationTests(OutputCacheEnabledFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.InitializeDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private HttpClient CreateGuestClient(string sessionId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(SessionHeader, sessionId);
        return client;
    }

    [Fact]
    public async Task GetCurrentCart_TwoGuestsWithDifferentSessions_EachGetsOwnCart()
    {
        using var guestA = CreateGuestClient(Guid.NewGuid().ToString());
        using var guestB = CreateGuestClient(Guid.NewGuid().ToString());

        var responseA = await guestA.GetAsync("/api/v1/carts/current");
        responseA.StatusCode.Should().Be(HttpStatusCode.OK);
        var cartA = await responseA.Content.ReadFromJsonAsync<CartDto>(TestJson.Options);

        var responseB = await guestB.GetAsync("/api/v1/carts/current");
        responseB.StatusCode.Should().Be(HttpStatusCode.OK);
        var cartB = await responseB.Content.ReadFromJsonAsync<CartDto>(TestJson.Options);

        cartA!.IsAnonymous.Should().BeTrue();
        cartB!.IsAnonymous.Should().BeTrue();
        cartB.CartId.Should().NotBe(cartA.CartId, "guest B must never receive guest A's cart");
        responseB.Headers.Age.Should().BeNull("a cart response must never come from the output cache");
    }

    [Fact]
    public async Task GetBrands_SecondRequest_IsServedFromOutputCache()
    {
        using var client = _factory.CreateClient();

        var first = await client.GetAsync("/api/v1/brands");
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstBody = await first.Content.ReadFromJsonAsync<List<BrandDto>>(TestJson.Options);

        // برند مستقیم در دیتابیس اضافه می‌شود (بدون عبور از API)، پس فقط پاسخ کش‌شده آن را نمی‌بیند.
        var newBrandName = $"Brand-{Guid.NewGuid():N}"[..20];
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Brand.Add(new Brand { Name = newBrandName, Slug = newBrandName.ToLowerInvariant(), IsActive = true });
            await db.SaveChangesAsync();
        }

        var second = await client.GetAsync("/api/v1/brands");
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondBody = await second.Content.ReadFromJsonAsync<List<BrandDto>>(TestJson.Options);

        second.Headers.Age.Should().NotBeNull("the second response must be a cache hit");
        secondBody.Should().BeEquivalentTo(firstBody);
        secondBody!.Select(b => b.Name).Should().NotContain(newBrandName);

        // query string جزو کلید نیست، پس query تصادفی ورودی تازه نمی‌سازد.
        var withRandomQuery = await client.GetAsync($"/api/v1/brands?x={Guid.NewGuid():N}");
        withRandomQuery.Headers.Age.Should().NotBeNull("random query strings must not create new cache entries");
    }

    [Fact]
    public async Task GetCategories_CachedResponse_CarriesRequestingOriginCorsHeader()
    {
        using var client = _factory.CreateClient();

        var fromFirstOrigin = new HttpRequestMessage(HttpMethod.Get, "/api/v1/categories");
        fromFirstOrigin.Headers.Add("Origin", "http://localhost:3000");
        var first = await client.SendAsync(fromFirstOrigin);
        first.StatusCode.Should().Be(HttpStatusCode.OK);

        var fromSecondOrigin = new HttpRequestMessage(HttpMethod.Get, "/api/v1/categories");
        fromSecondOrigin.Headers.Add("Origin", "http://localhost:5173");
        var second = await client.SendAsync(fromSecondOrigin);

        second.Headers.Age.Should().NotBeNull("the second response must be a cache hit");
        second.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("http://localhost:5173");
    }

    [Fact]
    public async Task GetProducts_List_IsNotOutputCached()
    {
        using var client = _factory.CreateClient();

        await client.GetAsync("/api/v1/products");
        var second = await client.GetAsync("/api/v1/products");

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        second.Headers.Age.Should().BeNull();
    }

    [Fact]
    public async Task Brands_Create_EvictsReferenceDataOutputCache()
    {
        using var client = _factory.CreateClient();
        var adminToken = await LoginAdminAsync(client);
        var suffix = Guid.NewGuid().ToString("N")[..6];

        // Warm cache & confirm HIT
        (await client.GetAsync("/api/v1/brands")).StatusCode.Should().Be(HttpStatusCode.OK);
        var cached = await client.GetAsync("/api/v1/brands");
        cached.Headers.Age.Should().NotBeNull("second anonymous GET must hit OutputCache");

        // Write through API -> must evict ReferenceData tag
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var createResp = await client.PostAsJsonAsync("/api/v1/brands", new CreateBrandDto
        {
            Name = $"EvictBrand-{suffix}",
            Slug = $"evict-brand-{suffix}"
        }, TestJson.Options);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);

        client.DefaultRequestHeaders.Authorization = null;
        var afterWrite = await client.GetAsync("/api/v1/brands");
        afterWrite.StatusCode.Should().Be(HttpStatusCode.OK);
        afterWrite.Headers.Age.Should().BeNull("creating a brand must evict ReferenceData OutputCache");
        var brands = await afterWrite.Content.ReadFromJsonAsync<List<BrandDto>>(TestJson.Options);
        brands!.Should().Contain(b => b.Slug == $"evict-brand-{suffix}");
    }

    [Fact]
    public async Task Product_UpsertStoreOffer_EvictsProductDetailOutputCache()
    {
        using var client = _factory.CreateClient();
        var adminToken = await LoginAdminAsync(client);
        var suffix = Guid.NewGuid().ToString("N")[..6];
        await EnsurePlatformWarehouseAsync();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"EvictCat-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var prod = await (await client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"EvictProd-{suffix}",
            Unit = UnitOfMeasurement.Piece,
            CategoryId = cat!.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);
        var variantId = prod!.Variants.First().VariantId;

        (await client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = 100_000m, AddedQuantity = 5m, Status = SellerProductStatus.Active },
            TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Warm ProductDetail OutputCache & confirm HIT
        client.DefaultRequestHeaders.Authorization = null;
        var first = await client.GetAsync($"/api/v1/products/{prod.ProductId}");
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var second = await client.GetAsync($"/api/v1/products/{prod.ProductId}");
        second.Headers.Age.Should().NotBeNull("second GET must hit ProductDetail OutputCache");
        (await second.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!.MinPrice.Should().Be(100_000m);

        // Update offer -> must evict both ICacheService AND OutputCache tag!
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        (await client.PutAsJsonAsync($"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = 275_000m, Status = SellerProductStatus.Active },
            TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        client.DefaultRequestHeaders.Authorization = null;
        var refreshed = await client.GetAsync($"/api/v1/products/{prod.ProductId}");
        refreshed.StatusCode.Should().Be(HttpStatusCode.OK);
        refreshed.Headers.Age.Should().BeNull("updating offer must evict ProductDetail OutputCache");
        (await refreshed.Content.ReadFromJsonAsync<ProductDto>(TestJson.Options))!.MinPrice.Should().Be(275_000m);
    }

    private static async Task<string> LoginAdminAsync(HttpClient client)
    {
        var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            PhoneNumber = "09123456789",
            Password = "Test@123",
            DeviceId = "cache-test-device"
        });
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);
        return auth!.AccessToken;
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-OC" };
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

        db.Warehouse.Add(new Warehouse { Name = "انبار مرکزی OC", AddressId = addr.AddressId, SellerId = null });
        await db.SaveChangesAsync();
    }
}