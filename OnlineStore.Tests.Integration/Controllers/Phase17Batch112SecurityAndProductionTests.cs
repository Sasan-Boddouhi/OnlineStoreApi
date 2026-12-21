using Application.Common.Constants;
using Application.Entities;
using Application.Interfaces;
using Application.Interfaces.Security;
using Application.Options;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.DTOs.Store;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Online_Store_Application.Extensions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Phase 17 (Batch 112) — تست‌های رگرسیون امنیت بحرانی، ارسال سفارش در حالت SingleVendor،
/// جلوگیری از Cache Poisoning، فیش بانکی خصوصی، DeviceId اجباری، ابطال نشست با تغییر شماره و Health Readiness.
/// </summary>
public class Phase17Batch112SecurityAndProductionTests : ControllerIntegrationTestBase
{
    private static readonly byte[] MinimalPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public Phase17Batch112SecurityAndProductionTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task Seller_CannotReadOrCancelOtherCustomersOrders_And_ManagerCannotCancel()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"دریل شارژی {suffix}", 300_000m, stock: 5m);

        // Customer creates an order
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
        var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
        {
            ShippingFullName = "مشتری اصلی B112",
            ShippingAddress = "تهران",
            ShippingPhoneNumber = "09120001121"
        }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        // Create a user with Seller role (and another with Manager role)
        var sellerToken = await CreateUserWithSystemRoleAndLoginAsync(RoleConstants.Seller);
        var managerToken = await CreateUserWithSystemRoleAndLoginAsync(RoleConstants.Manager);

        // Seller MUST get 404 on GET /orders/{id}, /receipt, /timeline, and POST /cancel
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sellerToken);
        (await Client.GetAsync($"/api/v1/orders/{order!.OrderId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetAsync($"/api/v1/orders/{order.OrderId}/receipt")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetAsync($"/api/v1/orders/{order.OrderId}/timeline")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Manager (orders.read only) CAN read order details, but MUST NOT cancel another customer's order
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        (await Client.GetAsync($"/api/v1/orders/{order.OrderId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/cancel", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SingleVendor_AdminCanShipAndDeliverCodOrder_EndToEnd()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"پیراهن نخی {suffix}", 450_000m, stock: 5m);
        var original = await ConfigureStoreSettingsAsync(adminToken, StoreMode.SingleVendor, enableCod: true, enableBankTransfer: true);

        try
        {
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
            var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مشتری تک‌فروشنده",
                ShippingAddress = "مشهد",
                ShippingPhoneNumber = "09120001122",
                PaymentMethod = OrderPaymentMethod.CashOnDelivery
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            order!.Status.Should().Be(OrderStatus.Processing);

            // Admin ships order via POST /api/v1/orders/{id}/ship (works in SingleVendor!)
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var shipResp = await Client.PostAsJsonAsync($"/api/v1/orders/{order.OrderId}/ship", new ShipOrderRequest
            {
                CarrierName = "تیپاکس",
                TrackingNumber = $"TPX-B112-{suffix}"
            }, TestJson.Options);
            shipResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var shipped = (await shipResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
            shipped.Status.Should().Be(OrderStatus.Shipped);

            // Admin delivers order -> PaidAtUtc set & status Delivered
            var deliverResp = await Client.PostAsync($"/api/v1/orders/{order.OrderId}/deliver", null);
            deliverResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var delivered = (await deliverResp.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
            delivered.Status.Should().Be(OrderStatus.Delivered);
            delivered.PaidAtUtc.Should().NotBeNull();
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task ParentCategoryCache_DoesNotCollideAcrossDifferentParentCategories()
    {
        var adminToken = await GetAdminTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        // Parent A -> Child A -> Product A
        var parentA = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"ParentA-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        var childA = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"ChildA-{suffix}", ParentCategoryId = parentA!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        var subA = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"SubA-{suffix}", CategoryId = childA!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);
        var prodA = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"ProdA-{suffix}",
            Unit = UnitOfMeasurement.Piece,
            CategoryId = childA.ProductCategoryId,
            SubcategoryId = subA!.SubcategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        // Parent B -> Child B -> Product B
        var parentB = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"ParentB-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        var childB = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"ChildB-{suffix}", ParentCategoryId = parentB!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        var subB = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"SubB-{suffix}", CategoryId = childB!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);
        var prodB = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"ProdB-{suffix}",
            Unit = UnitOfMeasurement.Piece,
            CategoryId = childB.ProductCategoryId,
            SubcategoryId = subB!.SubcategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        // Query Parent A, then immediately query Parent B -> MUST return distinct products (zero cache collision!)
        Client.DefaultRequestHeaders.Authorization = null;
        var listA = await Client.GetFromJsonAsync<PagedResult<ProductDto>>($"/api/v1/products?categoryId={parentA.ProductCategoryId}", TestJson.Options);
        var listB = await Client.GetFromJsonAsync<PagedResult<ProductDto>>($"/api/v1/products?categoryId={parentB.ProductCategoryId}", TestJson.Options);

        listA!.Items.Select(p => p.ProductId).Should().Contain(prodA!.ProductId).And.NotContain(prodB!.ProductId);
        listB!.Items.Select(p => p.ProductId).Should().Contain(prodB.ProductId).And.NotContain(prodA.ProductId);
    }

    [Fact]
    public async Task PrivateBankTransferReceipt_RequiresAuth_BlocksOtherUsers_And_CleansUpOldFileOnReupload()
    {
        var adminToken = await GetAdminTokenAsync();
        var ownerToken = await RegisterAndGetTokenAsync();
        var otherToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        await EnsurePlatformWarehouseAsync();
        var listingId = await CreateStoreProductAsync(adminToken, $"کفش ورزشی {suffix}", 600_000m, stock: 5m);
        var original = await ConfigureStoreSettingsAsync(adminToken, StoreMode.SingleVendor, enableCod: false, enableBankTransfer: true);

        try
        {
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            await Client.PostAsJsonAsync("/api/v1/carts/items", new AddCartItemDto { ListingId = listingId, Quantity = 1 }, TestJson.Options);
            var order = await (await Client.PostAsJsonAsync("/api/v1/carts/checkout", new CheckoutDto
            {
                ShippingFullName = "مالک فیش",
                ShippingAddress = "تهران",
                ShippingPhoneNumber = "09120001123",
                PaymentMethod = OrderPaymentMethod.BankTransfer
            }, TestJson.Options)).Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

            // First upload
            using (var form1 = BuildReceiptForm($"REF1-{suffix}"))
            {
                var up1 = await Client.PostAsync($"/api/v1/orders/{order!.OrderId}/bank-transfer/receipt/upload", form1);
                up1.StatusCode.Should().Be(HttpStatusCode.OK);
                var dto1 = (await up1.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options))!;
                dto1.BankTransferReceiptUrl.Should().Be($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/file");
            }

            string firstStoredKey;
            using (var scope = Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var raw = (await db.Order.AsNoTracking().FirstAsync(o => o.OrderId == order!.OrderId)).BankTransferReceiptUrl!;
                raw.Should().StartWith("private:");
                firstStoredKey = raw["private:".Length..];
            }

            var fileUrl = $"/api/v1/orders/{order!.OrderId}/bank-transfer/receipt/file";

            // Anonymous -> 401
            Client.DefaultRequestHeaders.Authorization = null;
            (await Client.GetAsync(fileUrl)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // Other customer -> 404
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
            (await Client.GetAsync(fileUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);

            // Owner -> 200 + PNG bytes
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            var ownerFile = await Client.GetAsync(fileUrl);
            ownerFile.StatusCode.Should().Be(HttpStatusCode.OK);
            ownerFile.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
            (await ownerFile.Content.ReadAsByteArrayAsync()).Should().Equal(MinimalPng);

            // Admin -> 200
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            (await Client.GetAsync(fileUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

            // Re-upload deletes old private file
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            using (var form2 = BuildReceiptForm($"REF2-{suffix}"))
            {
                (await Client.PostAsync($"/api/v1/orders/{order.OrderId}/bank-transfer/receipt/upload", form2))
                    .StatusCode.Should().Be(HttpStatusCode.OK);
            }

            using (var scope = Factory.Services.CreateScope())
            {
                var storage = scope.ServiceProvider.GetRequiredService<IStorageService>();
                (await storage.OpenPrivateReadAsync(firstStoredKey)).Should().BeNull("old private receipt file must be deleted on re-upload");
            }
        }
        finally
        {
            await RestoreSettingsAsync(adminToken, original);
        }
    }

    [Fact]
    public async Task Refresh_MissingDeviceId_Returns401SessionDeviceMismatch_And_RevokesSession()
    {
        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var reg = await Client.PostRegisterWithVerifiedPhoneAsync(Factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = "Dev",
            LastName = "Bind",
            DeviceId = "strict-device-1",
            DateOfBirth = "1370/01/01"
        });
        reg.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options))!;

        var missingDevResp = await Client.PostAsJsonAsync("/api/v1/auth/refresh", new { RefreshToken = auth.RefreshToken });
        missingDevResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var body = JsonDocument.Parse(await missingDevResp.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("code").GetString().Should().Be("SESSION_DEVICE_MISMATCH");

        // Even presenting the right DeviceId afterwards must fail because the session was revoked
        var retryResp = await Client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            RefreshToken = auth.RefreshToken,
            DeviceId = "strict-device-1"
        });
        retryResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AdminPhoneChange_RevokesExistingRefreshTokens()
    {
        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var newPhone = $"0913{Random.Shared.Next(1000000, 9999999):D7}";
        var reg = await Client.PostRegisterWithVerifiedPhoneAsync(Factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = "Phone",
            LastName = "Change",
            DeviceId = "phone-change-dev",
            DateOfBirth = "1370/01/01"
        });
        reg.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options))!;

        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var updateResp = await Client.PutAsJsonAsync($"/api/v1/users/{auth.User.UserId}", new
        {
            userId = auth.User.UserId,
            firstName = "Phone",
            lastName = "Change",
            phoneNumber = newPhone
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Old refresh token MUST be rejected even with matching DeviceId
        Client.DefaultRequestHeaders.Authorization = null;
        var refreshResp = await Client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            RefreshToken = auth.RefreshToken,
            DeviceId = "phone-change-dev"
        });
        refreshResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task JsonDepthGuard_RejectsOversizedJsonPayloadWith413()
    {
        var huge = "{\"x\":\"" + new string('a', 1_100_000) + "\"}";
        using var content = new StringContent(huge, Encoding.UTF8, "application/json");
        var resp = await Client.PostAsync("/api/v1/auth/login", content);
        resp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public void HealthCheckExtensions_RegistersReadyTagOnSqlServerAndRedis()
    {
        var services = new ServiceCollection();
        services.AddApplicationHealthChecks(
            new DatabaseOptions { DefaultConnection = "Server=localhost;Database=ShopDB;Trusted_Connection=True;" },
            new RedisOptions { Configuration = "localhost:6379", InstanceName = "Test:" });

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        options.Registrations.Single(r => r.Name == "sqlserver").Tags.Should().Contain("ready");
        options.Registrations.Single(r => r.Name == "redis").Tags.Should().Contain("ready");
    }

    private static MultipartFormDataContent BuildReceiptForm(string reference)
    {
        var form = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(MinimalPng);
        bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(bytes, "file", "receipt.png");
        form.Add(new StringContent(reference), "reference");
        return form;
    }

    private async Task<string> CreateUserWithSystemRoleAndLoginAsync(string roleCode)
    {
        const string password = "Passw0rd1";
        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var role = await db.Role.SingleAsync(r => r.Code == roleCode);

            var user = new User
            {
                FirstName = "B112",
                LastName = roleCode,
                PhoneNumber = phone,
                PasswordHash = hasher.Hash(password),
                SecurityStamp = Guid.NewGuid().ToString(),
                IsActive = true
            };
            db.User.Add(user);
            await db.SaveChangesAsync();

            db.UserRole.Add(new UserRole { UserId = user.UserId, RoleId = role.RoleId });
            await db.SaveChangesAsync();
        }

        Client.DefaultRequestHeaders.Authorization = null;
        var loginResp = await Client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            PhoneNumber = phone,
            Password = password,
            DeviceId = $"b112-{roleCode}-{Guid.NewGuid():N}"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await loginResp.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options))!;
        return auth.AccessToken;
    }

    private async Task<PublicStoreSettingsDto> ConfigureStoreSettingsAsync(string adminToken, StoreMode mode, bool enableCod, bool enableBankTransfer)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var current = (await Client.GetFromJsonAsync<PublicStoreSettingsDto>("/api/v1/store/settings", TestJson.Options))!;
        (await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = mode,
            StoreName = current.StoreName,
            CurrencyLabel = current.CurrencyLabel,
            EnableCod = enableCod,
            EnableBankTransfer = enableBankTransfer,
            BankTransferInstructions = "6037-9979-0000-0000"
        }, TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);
        return current;
    }

    private async Task RestoreSettingsAsync(string adminToken, PublicStoreSettingsDto original)
    {
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        await Client.PutAsJsonAsync("/api/v1/admin/store/settings", new UpdateStoreSettingsDto
        {
            StoreMode = original.StoreMode,
            StoreName = original.StoreName,
            CurrencyLabel = original.CurrencyLabel,
            EnableCod = original.EnableCod,
            EnableBankTransfer = original.EnableBankTransfer,
            BankTransferInstructions = original.BankTransferInstructions
        }, TestJson.Options);
    }

    private async Task<int> CreateStoreProductAsync(string adminToken, string name, decimal price, decimal stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B112-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B112-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = name,
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        var variantId = prod!.Variants.First().VariantId;
        var offer = await (await Client.PutAsJsonAsync(
            $"/api/v1/products/{prod.ProductId}/variants/{variantId}/offer",
            new UpsertStoreOfferDto { Price = price, AddedQuantity = stock }, TestJson.Options))
            .Content.ReadFromJsonAsync<StoreOfferDto>(TestJson.Options);

        return offer!.ListingId;
    }

    private async Task EnsurePlatformWarehouseAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.Warehouse.AnyAsync(w => w.SellerId == null))
            return;

        var province = new Province { ProvinceName = "تهران-B112" };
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

        db.Warehouse.Add(new Warehouse
        {
            Name = "انبار مرکزی B112",
            AddressId = addr.AddressId,
            SellerId = null
        });
        await db.SaveChangesAsync();
    }
}