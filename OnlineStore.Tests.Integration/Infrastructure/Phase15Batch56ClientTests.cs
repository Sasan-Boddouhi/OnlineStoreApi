using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Entities;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Infrastructure;

/// <summary>
/// Batch 56 (SEC-13/16/17/18، CEO-06). میزبان با راز BFF، پروکسی مورد اعتماد و نسخهٔ کمینهٔ اندروید.
/// </summary>
public sealed class BffTestFactory : IntegrationTestFactory<Program>
{
    public const string BffSecret = "bff-test-secret";
    public const string BffIp = "10.10.0.5";
    public const string AndroidReturnUrl = "https://app.example.test/pay/callback";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ClientApps:Bff:Secret"] = BffSecret,
            ["ForwardedHeaders:KnownProxies:0"] = BffIp,
            ["ForwardedHeaders:ForwardLimit"] = "1",
            ["ClientApps:MinimumAndroidVersion"] = "2.0.0",
            ["ClientApps:AndroidUpdateUrl"] = "https://play.example.test/app",
            ["PaymentGatewaySettings:ReturnTargets:android"] = AndroidReturnUrl,
            ["RateLimiting:Login:PermitLimit"] = "3",
            ["RateLimiting:Login:WindowSeconds"] = "60",
            ["RateLimiting:LoginPerIp:PermitLimit"] = "50",
            ["RateLimiting:LoginPerIp:WindowSeconds"] = "60",
            ["RateLimiting:Register:PermitLimit"] = "100",
            ["RateLimiting:Refresh:PermitLimit"] = "100",
            ["RateLimiting:PaymentInitiate:PermitLimit"] = "100",
            ["OpenTelemetry:Enabled"] = "false",
            ["OutputCaching:Enabled"] = "false"
        }));

        builder.ConfigureServices(services =>
            services.AddSingleton<IStartupFilter, PeerIpStartupFilter>());
    }
}

public class Phase15Batch56ClientTests : IClassFixture<BffTestFactory>, IAsyncLifetime
{
    private const string LoginUrl = "/api/v1/auth/login";
    private const string BffHeader = "X-Bff-Secret";

    private readonly BffTestFactory _factory;
    private readonly HttpClient _client;

    public Phase15Batch56ClientTests(BffTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task TrustedBff_WithTheSecret_GivesEachForwardedBrowserItsOwnLoginBucket()
    {
        const string phone = "09120005601";
        const string browserA = "198.51.100.201";
        const string browserB = "198.51.100.202";

        for (var i = 0; i < 3; i++)
            (await LoginThroughBffAsync(phone, browserA, BffTestFactory.BffSecret)).StatusCode
                .Should().Be(HttpStatusCode.Unauthorized, $"attempt {i + 1} of browser A is inside its quota");

        (await LoginThroughBffAsync(phone, browserA, BffTestFactory.BffSecret)).StatusCode
            .Should().Be(HttpStatusCode.TooManyRequests, "browser A has used its (IP, phone) quota");

        (await LoginThroughBffAsync(phone, browserB, BffTestFactory.BffSecret)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized,
                "the BFF is trusted, so the resolved client IP is the browser's address and browser B has a fresh bucket");
    }

    [Fact]
    public async Task Bff_WithoutTheSecret_IgnoresForwardedAddresses_AndBrowsersShareOneBucket()
    {
        const string phone = "09120005602";
        const string browserA = "198.51.100.211";
        const string browserB = "198.51.100.212";

        for (var i = 0; i < 3; i++)
            (await LoginThroughBffAsync(phone, browserA, secret: null)).StatusCode
                .Should().Be(HttpStatusCode.Unauthorized, $"attempt {i + 1} still uses the BFF address as the key");

        (await LoginThroughBffAsync(phone, browserB, secret: null)).StatusCode
            .Should().Be(HttpStatusCode.TooManyRequests,
                "without the secret both forwarded addresses collapse to the BFF IP, so the bucket is shared");
    }

    [Fact]
    public async Task AppVersion_BelowTheConfiguredMinimum_Returns426_ButConfigStaysOpen()
    {
        var configRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/app/config");
        configRequest.Headers.Add("X-Client-Platform", "android");
        configRequest.Headers.Add("X-App-Version", "1.0.0");
        var config = await _client.SendAsync(configRequest);

        config.StatusCode.Should().Be(HttpStatusCode.OK, "an outdated app must still be able to read the update URL");
        var body = await config.Content.ReadFromJsonAsync<BusinessLogic.DTOs.App.AppConfigDto>(TestJson.Options);
        body!.MinimumAndroidVersion.Should().Be("2.0.0");
        body.AndroidUpdateUrl.Should().Be("https://play.example.test/app");

        var oldApp = new HttpRequestMessage(HttpMethod.Get, "/api/v1/shipping-methods");
        oldApp.Headers.Add("X-Client-Platform", "android");
        oldApp.Headers.Add("X-App-Version", "1.9.9");
        var rejected = await _client.SendAsync(oldApp);

        rejected.StatusCode.Should().Be((HttpStatusCode)426);
        using var document = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
        document.RootElement.GetProperty("code").GetString().Should().Be("APP_UPDATE_REQUIRED");

        var currentApp = new HttpRequestMessage(HttpMethod.Get, "/api/v1/shipping-methods");
        currentApp.Headers.Add("X-Client-Platform", "android");
        currentApp.Headers.Add("X-App-Version", "2.0.0");
        (await _client.SendAsync(currentApp)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Login_RecordsClientPlatformAndAppVersionOnTheSession()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, LoginUrl)
        {
            Content = JsonContent.Create(new
            {
                PhoneNumber = "09123456789",
                Password = "Test@123",
                DeviceId = "b56-platform-session"
            })
        };
        request.Headers.Add(PeerIpHeader, "203.0.113.90");
        request.Headers.Add("X-Client-Platform", "android");
        request.Headers.Add("X-App-Version", "2.4.1");

        var response = await _client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await db.UserSession.AsNoTracking().SingleAsync(s => s.DeviceId == "b56-platform-session");

        session.UserAgent.Should().Contain("platform=android").And.Contain("app=2.4.1");
        session.IpAddress.Should().Be("203.0.113.90");
    }

    [Fact]
    public async Task Refresh_FromAnotherDeviceId_Returns401_AndRevokesTheSession()
    {
        const string phone = "09120005603";
        var register = await _client.PostRegisterWithVerifiedPhoneAsync(_factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = "B56",
            LastName = "Device",
            DeviceId = "device-A",
            DateOfBirth = "1370/01/01"
        });

        register.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await register.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);

        var response = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            RefreshToken = auth!.RefreshToken,
            DeviceId = "device-B"
        });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("code").GetString().Should().Be("SESSION_DEVICE_MISMATCH");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await db.UserSession.AsNoTracking().SingleAsync(s => s.DeviceId == "device-A");
        session.Status.Should().Be(UserSession.SessionStatus.Revoked);
    }

    [Fact]
    public async Task PaymentInitiate_ReturnTargetAndroid_UsesTheConfiguredAppAddress()
    {
        var (buyerToken, orderId) = await CreateOrderAsync();
        _factory.PaymentGateway.Reset();

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        var response = await _client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest
        {
            OrderId = orderId,
            ReturnTarget = "android"
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _factory.PaymentGateway.InitiateCalls.Should().NotBeEmpty();
        _factory.PaymentGateway.InitiateCalls.Last().CallbackUrl.Should().Be(BffTestFactory.AndroidReturnUrl);
    }

    [Fact]
    public async Task PaymentInitiate_WithAnUnknownReturnTarget_Returns422()
    {
        var (buyerToken, orderId) = await CreateOrderAsync();

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        var response = await _client.PostAsJsonAsync("/api/v1/payments/initiate", new InitiatePaymentRequest
        {
            OrderId = orderId,
            ReturnTarget = "desktop"
        });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    // ==================== helpers ====================

    private const string PeerIpHeader = RateLimitingTestFactory.PeerIpHeader;

    private Task<HttpResponseMessage> LoginThroughBffAsync(string phone, string forwardedFor, string? secret)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, LoginUrl)
        {
            Content = JsonContent.Create(new { PhoneNumber = phone, Password = "Wrong@123", DeviceId = "b56-bff" })
        };
        request.Headers.Add(PeerIpHeader, BffTestFactory.BffIp);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (secret is not null)
            request.Headers.Add(BffHeader, secret);

        return _client.SendAsync(request);
    }

    private async Task<(string Token, int OrderId)> CreateOrderAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cart = scope.ServiceProvider.GetRequiredService<ICartService>();

        var sellerUser = new User
        {
            FirstName = "B56",
            LastName = "Seller",
            PhoneNumber = $"09{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.User.Add(sellerUser);
        await db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B56Shop-{Guid.NewGuid():N}",
            Status = SellerStatus.Approved,
            IsActive = true
        };
        db.Seller.Add(seller);

        var product = new Product
        {
            Name = $"B56-{Guid.NewGuid():N}",
            
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        db.Product.Add(product);
        await db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        db.ProductVariant.Add(variant);
        await db.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = 100_000m,
            Status = SellerProductStatus.Active
        };
        db.SellerProduct.Add(listing);

        var province = new Province { ProvinceName = $"P-{Guid.NewGuid():N}" };
        db.Province.Add(province);
        await db.SaveChangesAsync();
        var city = new City { CityName = $"C-{Guid.NewGuid():N}", ProvinceId = province.ProvinceId };
        db.City.Add(city);
        await db.SaveChangesAsync();
        var address = new Address
        {
            CityId = city.CityId,
            StreetAddress = "Warehouse St",
            Plaque = "1",
            Unit = "1",
            PostalCode = "1234567890",
            RecipientFirstName = "B56",
            RecipientLastName = "Shop",
            UserId = sellerUser.UserId
        };
        db.Address.Add(address);
        await db.SaveChangesAsync();
        var warehouse = new Warehouse { Name = $"W-{Guid.NewGuid():N}", SellerId = seller.SellerId, AddressId = address.AddressId };
        db.Warehouse.Add(warehouse);
        await db.SaveChangesAsync();
        db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, 10m));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // خریدار: ثبت‌نام واقعی برای گرفتن توکن.
        var buyerPhone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var register = await _client.PostRegisterWithVerifiedPhoneAsync(_factory, new
        {
            PhoneNumber = buyerPhone,
            Password = "Customer@123",
            FirstName = "B56",
            LastName = "Buyer",
            DeviceId = $"device-{Guid.NewGuid():N}",
            DateOfBirth = "1370/01/01"
        });
        register.EnsureSuccessStatusCode();
        var auth = await register.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);
        var buyerUserId = await db.User.AsNoTracking().Where(u => u.PhoneNumber == buyerPhone).Select(u => u.UserId).SingleAsync();

        // سرویس‌های resolved از همین scope (نه HTTP) کاربر جاری را از fake می‌خوانند.
        var fakeUser = (FakeCurrentUserService)scope.ServiceProvider.GetRequiredService<Application.Interfaces.ICurrentUserService>();
        fakeUser.CurrentUserId = buyerUserId;
        fakeUser.CurrentUserRole = "Customer";

        var checkout = scope.ServiceProvider.GetRequiredService<ICheckoutService>();
        await cart.AddItemAsync(buyerUserId, null, new AddCartItemDto { ListingId = listing.ListingId, Quantity = 1 });
        var order = await checkout.CheckoutAsync(buyerUserId, null, new CheckoutDto
        {
            ShippingFullName = "B56 Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = buyerPhone
        });

        return (auth!.AccessToken, order.OrderId);
    }
}
