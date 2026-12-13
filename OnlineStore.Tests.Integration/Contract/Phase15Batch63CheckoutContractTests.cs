using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Contract;

/// <summary>
/// Batch 63 — قرارداد checkout: پیش‌فاکتور <c>POST carts/quote</c>، آدرس ذخیره‌شده با <c>addressId</c>،
/// هدر <c>Idempotency-Key</c> و کلید idempotency پرداخت به‌ازای هر سفارش.
/// </summary>
public class Phase15Batch63CheckoutContractTests : ControllerIntegrationTestBase
{
    public Phase15Batch63CheckoutContractTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private AppDbContext Db => GetService<AppDbContext>();
    private ICartService CartService => GetService<ICartService>();
    private ICheckoutService CheckoutService => GetService<ICheckoutService>();
    private IInventoryService InventoryService => GetService<IInventoryService>();

    [Fact]
    public async Task Quote_ReturnsCheckoutTotals_WithoutWritingOrReservingAnything()
    {
        var (buyer, _) = await CreateUserAsync();
        var listingId = await CreateListingAsync(price: 120_000m, stock: 5m);
        SetCurrentUser(buyer.UserId, "Customer");

        await CartService.AddItemAsync(
            buyer.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 2 });

        var shippingMethodId = await CreateShippingMethodAsync(45m);
        var ordersBefore = await Db.Order.CountAsync();
        var availableBefore = await InventoryService.GetAvailableAsync(listingId);

        var quote = await CheckoutService.QuoteAsync(
            buyer.UserId, null, new CartQuoteRequest { ShippingMethodId = shippingMethodId });

        quote.ItemsTotal.Should().Be(240_000m);
        quote.DiscountAmount.Should().Be(0m);
        quote.ShippingTotal.Should().Be(45m);
        quote.PayableTotal.Should().Be(240_045m);
        quote.CouponApplied.Should().BeFalse();
        quote.ShippingMethodId.Should().Be(shippingMethodId);
        quote.Groups.Should().ContainSingle();
        quote.Groups[0].SubTotal.Should().Be(240_000m);
        quote.Groups[0].ShippingAmount.Should().Be(45m);

        // The quote is a pure preview: no order, no reservation, no cart mutation.
        (await Db.Order.CountAsync()).Should().Be(ordersBefore);
        (await Db.CartItem.CountAsync()).Should().Be(1);
        (await InventoryService.GetAvailableAsync(listingId)).Should().Be(availableBefore);

        // The real checkout charges exactly the quoted total.
        var order = await CheckoutService.CheckoutAsync(buyer.UserId, null, new CheckoutDto
        {
            ShippingFullName = "B63 Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = "09120000000",
            ShippingMethodId = shippingMethodId
        });

        order.TotalAmount.Should().Be(quote.PayableTotal);
    }

    [Fact]
    public async Task Quote_AppliesCouponDiscount_WithoutConsumingTheCoupon()
    {
        var (buyer, _) = await CreateUserAsync();
        var listingId = await CreateListingAsync(price: 100_000m, stock: 5m);
        SetCurrentUser(buyer.UserId, "Customer");

        await CartService.AddItemAsync(
            buyer.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });

        var coupon = new Coupon
        {
            Code = $"B63{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
            DiscountPercentage = 10m,
            IsActive = true
        };
        Db.Coupon.Add(coupon);
        await Db.SaveChangesAsync();

        var quote = await CheckoutService.QuoteAsync(
            buyer.UserId, null, new CartQuoteRequest { CouponCode = coupon.Code });

        quote.CouponApplied.Should().BeTrue();
        quote.CouponCode.Should().Be(coupon.Code);
        quote.DiscountAmount.Should().Be(10_000m);
        quote.PayableTotal.Should().Be(90_000m);

        Db.ChangeTracker.Clear();
        (await Db.Coupon.AsNoTracking().SingleAsync(c => c.CouponId == coupon.CouponId))
            .UsedCount.Should().Be(0, "a quote must not consume the coupon");
    }

    [Fact]
    public async Task Checkout_WithOwnedAddressId_SnapshotsTheSavedAddressAndIgnoresFreeText()
    {
        var (buyer, _) = await CreateUserAsync();
        var listingId = await CreateListingAsync(price: 50_000m, stock: 5m);
        SetCurrentUser(buyer.UserId, "Customer");

        await CartService.AddItemAsync(
            buyer.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });

        var (provinceName, cityName, addressId) = await CreateAddressAsync(buyer.UserId);

        var order = await CheckoutService.CheckoutAsync(buyer.UserId, null, new CheckoutDto
        {
            AddressId = addressId,
            ShippingPhoneNumber = "09120000000",
            // Ignored when addressId is present.
            ShippingFullName = "Ignored Name",
            ShippingAddress = "Ignored Street",
            ShippingProvince = "Ignored Province"
        });

        Db.ChangeTracker.Clear();
        var saved = await Db.Order.AsNoTracking().SingleAsync(o => o.OrderId == order.OrderId);

        saved.ShippingFullName.Should().Be("B63 Recipient");
        saved.ShippingAddress.Should().Contain("Street 12").And.Contain("پلاک 7").And.Contain("واحد 3");
        saved.ShippingProvince.Should().Be(provinceName);
        saved.ShippingCity.Should().Be(cityName);
        saved.ShippingPostalCode.Should().Be("1234567890");
    }

    [Fact]
    public async Task Checkout_WithAnotherUsersAddressId_IsForbidden()
    {
        var (buyer, _) = await CreateUserAsync();
        var (other, _) = await CreateUserAsync();
        var listingId = await CreateListingAsync(price: 50_000m, stock: 5m);
        SetCurrentUser(buyer.UserId, "Customer");

        await CartService.AddItemAsync(
            buyer.UserId, null, new AddCartItemDto { ListingId = listingId, Quantity = 1 });

        var (_, _, otherAddressId) = await CreateAddressAsync(other.UserId);

        var act = () => CheckoutService.CheckoutAsync(buyer.UserId, null, new CheckoutDto
        {
            AddressId = otherAddressId,
            ShippingPhoneNumber = "09120000000"
        });

        var ex = await act.Should().ThrowAsync<ForbiddenException>();
        ex.And.Code.Should().Be("ADDRESS_FORBIDDEN");
        (await Db.Order.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Checkout_IdempotencyKeyHeader_ReturnsTheSameOrderOnReplay()
    {
        var (token, userId) = await RegisterCustomerAsync();
        var listingId = await CreateListingAsync(price: 80_000m, stock: 5m);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var add = await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listingId, Quantity = 1 });
        add.StatusCode.Should().Be(HttpStatusCode.OK, await add.Content.ReadAsStringAsync());

        var key = $"b63-{Guid.NewGuid():N}";

        async Task<HttpResponseMessage> CheckoutAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/carts/checkout")
            {
                Content = JsonContent.Create(new
                {
                    ShippingFullName = "B63 Header",
                    ShippingAddress = "Tehran",
                    ShippingPhoneNumber = "09120000000"
                }, options: TestJson.Options)
            };
            request.Headers.Add("Idempotency-Key", key);
            return await Client.SendAsync(request);
        }

        var first = await CheckoutAsync();
        first.StatusCode.Should().Be(HttpStatusCode.OK, await first.Content.ReadAsStringAsync());
        var firstOrder = await first.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        // The cart is empty now; the replay must still return the first order rather than fail on CART_EMPTY.
        var second = await CheckoutAsync();
        second.StatusCode.Should().Be(HttpStatusCode.OK, await second.Content.ReadAsStringAsync());
        var secondOrder = await second.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        secondOrder!.OrderId.Should().Be(firstOrder!.OrderId);
        (await Db.Order.CountAsync(o => o.Customer.UserId == userId)).Should().Be(1);
    }

    // ==================== helpers ====================

    private void SetCurrentUser(int userId, string role)
    {
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = userId;
        fake.CurrentUserRole = role;
    }

    private async Task<(User User, Customer Customer)> CreateUserAsync()
    {
        var user = new User
        {
            FirstName = "B63",
            LastName = "User",
            PhoneNumber = $"0916{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        Db.User.Add(user);
        await Db.SaveChangesAsync();

        var customer = new Customer { UserId = user.UserId };
        Db.Customer.Add(customer);
        await Db.SaveChangesAsync();

        return (user, customer);
    }

    private async Task<int> CreateListingAsync(decimal price, decimal stock)
    {
        var (sellerUser, _) = await CreateUserAsync();

        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B63Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        Db.Seller.Add(seller);

        var product = new Product
        {
            Name = $"B63-{Guid.NewGuid():N}"[..30],
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        Db.Product.Add(product);
        await Db.SaveChangesAsync();

        var variant = new ProductVariant { ProductId = product.ProductId, Name = "Default", IsActive = true };
        Db.ProductVariant.Add(variant);
        await Db.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = price,
            Status = SellerProductStatus.Active
        };
        Db.SellerProduct.Add(listing);
        await Db.SaveChangesAsync();

        var warehouse = await Db.Warehouse.FirstAsync(w => w.SellerId == null);
        Db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, stock));
        await Db.SaveChangesAsync();

        Db.ChangeTracker.Clear();
        return listing.ListingId;
    }

    private async Task<int> CreateShippingMethodAsync(decimal baseCost)
    {
        var method = new ShippingMethod
        {
            Name = $"B63-{Guid.NewGuid():N}"[..20],
            Slug = $"b63-{Guid.NewGuid():N}"[..20],
            BaseCost = baseCost,
            IsActive = true
        };
        Db.ShippingMethod.Add(method);
        await Db.SaveChangesAsync();
        return method.ShippingMethodId;
    }

    private async Task<(string ProvinceName, string CityName, int AddressId)> CreateAddressAsync(int userId)
    {
        var province = new Province { ProvinceName = $"B63P-{Guid.NewGuid():N}"[..20] };
        Db.Province.Add(province);
        await Db.SaveChangesAsync();

        var city = new City { CityName = $"B63C-{Guid.NewGuid():N}"[..20], ProvinceId = province.ProvinceId };
        Db.City.Add(city);
        await Db.SaveChangesAsync();

        var address = new Address
        {
            CityId = city.CityId,
            StreetAddress = "Street 12",
            Plaque = "7",
            Unit = "3",
            PostalCode = "1234567890",
            RecipientFirstName = "B63",
            RecipientLastName = "Recipient",
            ExtraDescription = "Near the park",
            UserId = userId
        };
        Db.Address.Add(address);
        await Db.SaveChangesAsync();

        return (province.ProvinceName, city.CityName, address.AddressId);
    }

    private async Task<(string Token, int UserId)> RegisterCustomerAsync()
    {
        var phone = $"0915{Random.Shared.Next(1000000, 9999999):D7}";
        var response = await Client.PostRegisterWithVerifiedPhoneAsync(Factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = "B63",
            LastName = "Buyer",
            DeviceId = $"b63-{Guid.NewGuid():N}",
            DateOfBirth = "1370/01/01"
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        var auth = await response.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);

        Db.ChangeTracker.Clear();
        var userId = await Db.User.AsNoTracking()
            .Where(u => u.PhoneNumber == phone)
            .Select(u => u.UserId)
            .SingleAsync();

        return (auth!.AccessToken, userId);
    }
}
