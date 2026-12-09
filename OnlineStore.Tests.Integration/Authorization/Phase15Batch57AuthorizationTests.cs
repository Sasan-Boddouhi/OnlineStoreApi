using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Common.Constants;
using Application.Entities;
using Application.Interfaces.Security;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Authorization;

/// <summary>
/// Batch 57 (F-21، SEC-02) — یک مدل مجوز: تصمیم دسترسی از RolePermission می‌آید، نه از نام نقش.
///  • نقش سفارشی با orders.read هر سفارشی را می‌خواند (پیش‌تر نام «Admin» شرط بود).
///  • نقشی که فقط در نام «Admin» دارد ولی مجوز ندارد، سفارش دیگری را نمی‌خواند.
///  • auth/me نقش‌ها و مجوزهای مؤثر را برمی‌گرداند (و نام/تلفن را از دیتابیس، نه claim حذف‌شده).
/// </summary>
public class Phase15Batch57AuthorizationTests : ControllerIntegrationTestBase
{
    private const string Password = "Passw0rd1";

    public Phase15Batch57AuthorizationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task CustomRoleWithAdminFull_CanReadAnotherCustomersOrder()
    {
        var orderId = await CreateOrderAsync();
        var token = await CreateUserWithRoleAsync("OrderAuditor", PermissionCodes.AdminFull);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await Client.GetAsync($"/api/v1/orders/{orderId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK,
            "admin.full grants the admin capabilities; the role name itself means nothing");
    }

    [Fact]
    public async Task ANameThatContainsAdminWithoutThePermission_CannotReadAnotherCustomersOrder()
    {
        var orderId = await CreateOrderAsync();
        // نام نقش شبیه Admin است، ولی هیچ مجوزی ندارد.
        var token = await CreateUserWithRoleAsync("ShopAdmin", permissionCode: null);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await Client.GetAsync($"/api/v1/orders/{orderId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "a role name must never grant access without a permission row");
    }

    [Fact]
    public async Task Me_ReturnsRolesAndEffectivePermissions_FromTheDatabase()
    {
        var token = await CreateUserWithRoleAsync("MeAuditor", PermissionCodes.OrdersRead);
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.GetAsync("/api/v1/auth/me");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var profile = await response.Content.ReadFromJsonAsync<BusinessLogic.DTOs.User.UserProfileDto>(TestJson.Options);
        profile.Should().NotBeNull();
        profile!.UserId.Should().BeGreaterThan(0);
        profile.FullName.Should().NotBeNullOrWhiteSpace("the name now comes from the database, not from a removed JWT claim");
        profile.PhoneNumber.Should().NotBeNullOrWhiteSpace();
        profile.Roles.Should().Contain("MeAuditor");
        profile.Permissions.Should().Contain(PermissionCodes.OrdersRead);
    }

    // ==================== helpers ====================

    /// <summary>نقش سفارشی می‌سازد (اختیاری با یک مجوز)، کاربری با همان نقش و رمز می‌سازد و توکن ورود برمی‌گرداند.</summary>
    private async Task<string> CreateUserWithRoleAsync(string roleCode, string? permissionCode)
    {
        var db = GetService<AppDbContext>();
        var hasher = GetService<IPasswordHasher>();

        var role = new Role { Code = roleCode, DisplayName = roleCode, IsSystem = false };
        db.Role.Add(role);
        await db.SaveChangesAsync();

        if (permissionCode is not null)
        {
            var permissionId = await db.Permission
                .Where(p => p.Code == permissionCode)
                .Select(p => p.PermissionId)
                .SingleAsync();
            db.RolePermission.Add(new RolePermission { RoleId = role.RoleId, PermissionId = permissionId });
        }

        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var user = new User
        {
            FirstName = "Batch57",
            LastName = roleCode,
            PhoneNumber = phone,
            PasswordHash = hasher.Hash(Password),
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        db.User.Add(user);
        await db.SaveChangesAsync();

        db.UserRole.Add(new UserRole { UserId = user.UserId, RoleId = role.RoleId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            PhoneNumber = phone,
            Password,
            DeviceId = $"device-{Guid.NewGuid():N}"
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await login.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);
        return auth!.AccessToken;
    }

    private async Task<int> CreateOrderAsync()
    {
        var db = GetService<AppDbContext>();

        var sellerUser = new User
        {
            FirstName = "B57",
            LastName = "Seller",
            PhoneNumber = $"09{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.User.Add(sellerUser);
        await db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B57Shop-{Guid.NewGuid():N}",
            Status = SellerStatus.Approved,
            IsActive = true
        };
        db.Seller.Add(seller);

        var product = new Product
        {
            Name = $"B57-{Guid.NewGuid():N}",
            Price = 100_000m,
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
            RecipientFirstName = "B57",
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

        var buyer = new User
        {
            FirstName = "B57",
            LastName = "Buyer",
            PhoneNumber = $"09{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.User.Add(buyer);
        await db.SaveChangesAsync();
        db.Customer.Add(new Customer { UserId = buyer.UserId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var fake = (FakeCurrentUserService)GetService<Application.Interfaces.ICurrentUserService>();
        fake.CurrentUserId = buyer.UserId;
        fake.CurrentUserRole = "Customer";

        var cart = GetService<ICartService>();
        await cart.AddItemAsync(buyer.UserId, null, new AddCartItemDto { ListingId = listing.ListingId, Quantity = 1 });
        var order = await cart.CheckoutAsync(buyer.UserId, null, new CheckoutDto
        {
            ShippingFullName = "B57 Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = "09120000000"
        });

        return order.OrderId;
    }
}