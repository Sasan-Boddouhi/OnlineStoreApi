using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using Application.Interfaces;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Dashboard;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.Services.Interfaces;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Contract;

/// <summary>
/// Batch 68 — پاسخ‌های نوع‌دار و CancellationToken روی همهٔ اکشن‌ها، به‌همراه یک مسیر سرتاسری خرید.
/// </summary>
public class Phase15Batch68TypedResponsesTests : ControllerIntegrationTestBase
{
    public Phase15Batch68TypedResponsesTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private static IEnumerable<MethodInfo> ControllerActions() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes().Any(a =>
                a.GetType().Name is "HttpGetAttribute" or "HttpPostAttribute" or "HttpPutAttribute"
                    or "HttpPatchAttribute" or "HttpDeleteAttribute"));

    [Fact]
    public void EveryAction_ReturnsATypedActionResult()
    {
        var untyped = ControllerActions()
            .Where(m => m.ReturnType == typeof(Task<IActionResult>) || m.ReturnType == typeof(IActionResult))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToList();

        untyped.Should().BeEmpty("every action should return Task<ActionResult<T>> or Task<ActionResult>");
    }

    [Fact]
    public void EveryAsyncAction_AcceptsACancellationToken()
    {
        var missing = ControllerActions()
            .Where(m => typeof(Task).IsAssignableFrom(m.ReturnType))
            .Where(m => !m.GetParameters().Any(p => p.ParameterType == typeof(CancellationToken)))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToList();

        missing.Should().BeEmpty("every async action should accept a CancellationToken");
    }

    [Fact]
    public async Task HappyPath_RegisterQuoteCheckoutPayAndRead()
    {
        var phone = $"0913{Random.Shared.Next(1000000, 9999999):D7}";
        var register = await Client.PostRegisterWithVerifiedPhoneAsync(Factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = "B68",
            LastName = "Buyer",
            DeviceId = $"b68-{Guid.NewGuid():N}",
            DateOfBirth = "1370/01/01"
        });
        register.StatusCode.Should().Be(HttpStatusCode.OK, await register.Content.ReadAsStringAsync());
        var auth = await register.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        var (listingId, sellerUserId) = await SeedListingAsync(price: 120_000m);
        var add = await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listingId, Quantity = 2 });
        add.StatusCode.Should().Be(HttpStatusCode.OK, await add.Content.ReadAsStringAsync());

        var shippingMethodId = await CreateShippingMethodAsync(50m);

        var quote = await Client.PostAsJsonAsync("/api/v1/carts/quote", new { ShippingMethodId = shippingMethodId });
        quote.StatusCode.Should().Be(HttpStatusCode.OK, await quote.Content.ReadAsStringAsync());
        var quoteDto = await quote.Content.ReadFromJsonAsync<CartQuoteDto>(TestJson.Options);
        quoteDto!.PayableTotal.Should().Be(240_050m);

        using var checkoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/carts/checkout")
        {
            Content = JsonContent.Create(new
            {
                ShippingFullName = "B68 Buyer",
                ShippingAddress = "Tehran",
                ShippingPhoneNumber = "09120000000",
                ShippingMethodId = shippingMethodId
            }, options: TestJson.Options)
        };
        checkoutRequest.Headers.Add("Idempotency-Key", $"b68-{Guid.NewGuid():N}");
        var checkout = await Client.SendAsync(checkoutRequest);
        checkout.StatusCode.Should().Be(HttpStatusCode.OK, await checkout.Content.ReadAsStringAsync());
        var order = await checkout.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);

        order!.TotalAmount.Should().Be(quoteDto.PayableTotal);

        var initiate = await Client.PostAsJsonAsync("/api/v1/payments/initiate", new { OrderId = order.OrderId });
        initiate.StatusCode.Should().Be(HttpStatusCode.OK, await initiate.Content.ReadAsStringAsync());
        var initiation = await initiate.Content.ReadFromJsonAsync<InitiatePaymentResultDto>(TestJson.Options);

        var verify = await Client.PostAsync($"/api/v1/payments/verify?authority={Uri.EscapeDataString(initiation!.Authority!)}", null);
        verify.StatusCode.Should().Be(HttpStatusCode.OK, await verify.Content.ReadAsStringAsync());

        var details = await Client.GetAsync($"/api/v1/orders/{order.OrderId}");
        details.StatusCode.Should().Be(HttpStatusCode.OK, await details.Content.ReadAsStringAsync());
        var detailsDto = await details.Content.ReadFromJsonAsync<OrderDetailsDto>(TestJson.Options);

        detailsDto!.Status.Should().Be(Application.Entities.OrderStatus.Processing);
        detailsDto.Payment.Should().NotBeNull();
        detailsDto.Payment!.State.Should().Be(Application.Entities.PaymentState.Succeeded);

        // Batch 69 freeze e2e: ship → deliver → the seller's payout is visible with its hold date.
        var groupId = detailsDto.Groups.Single().OrderSellerGroupId;
        var fake = (FakeCurrentUserService)GetService<ICurrentUserService>();
        fake.CurrentUserId = sellerUserId;
        fake.CurrentUserRole = "Seller";

        var dashboard = GetService<ISellerDashboardService>();
        await dashboard.ShipSellerGroupAsync(order.OrderId, groupId, new ShipSellerGroupRequest
        {
            CarrierName = "Post",
            TrackingNumber = "B68-TRK"
        });
        await dashboard.DeliverSellerGroupAsync(order.OrderId, groupId);

        var payouts = await GetService<ISellerPayoutService>().GetMyPayoutsAsync();
        payouts.Items.Should().ContainSingle();
        payouts.Items[0].NetAmount.Should().BeGreaterThan(0);
        payouts.Items[0].AvailableAtUtc.Should().BeAfter(DateTime.UtcNow, "the payout is on hold for the return window");

        var after = await Client.GetAsync($"/api/v1/orders/{order.OrderId}");
        after.StatusCode.Should().Be(HttpStatusCode.OK, await after.Content.ReadAsStringAsync());
        var afterDto = await after.Content.ReadFromJsonAsync<OrderDetailsDto>(TestJson.Options);
        afterDto!.Groups.Single().Status.Should().Be(Application.Entities.SellerGroupStatus.Delivered);
        afterDto.CanRequestReturn.Should().BeTrue();
        afterDto.ReturnDeadlineUtc.Should().NotBeNull();
    }

    private async Task<(int ListingId, int SellerUserId)> SeedListingAsync(decimal price)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataLayer.Context.AppDbContext>();

        var sellerUser = new Application.Entities.User
        {
            FirstName = "B68",
            LastName = "Seller",
            PhoneNumber = $"0914{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            UserType = Application.Entities.UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        db.User.Add(sellerUser);
        await db.SaveChangesAsync();

        var seller = new Application.Entities.Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B68Shop-{Guid.NewGuid():N}"[..30],
            Status = Application.Entities.SellerStatus.Approved,
            IsActive = true
        };
        db.Seller.Add(seller);

        var product = new Application.Entities.Product
        {
            Name = $"B68-{Guid.NewGuid():N}"[..30],
            SubcategoryId = 1,
            Unit = Application.Entities.UnitOfMeasurement.Piece,
            IsActive = true
        };
        db.Product.Add(product);
        await db.SaveChangesAsync();

        var variant = new Application.Entities.ProductVariant
        {
            ProductId = product.ProductId,
            Name = "Default",
            IsActive = true
        };
        db.ProductVariant.Add(variant);
        await db.SaveChangesAsync();

        var listing = new Application.Entities.SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = price,
            Status = Application.Entities.SellerProductStatus.Active
        };
        db.SellerProduct.Add(listing);
        await db.SaveChangesAsync();

        var warehouse = await db.Warehouse.FirstAsync(w => w.SellerId == null);
        db.Inventory.Add(new Application.Entities.Inventory(listing.ListingId, warehouse.WarehouseId, 10m));
        await db.SaveChangesAsync();

        return (listing.ListingId, sellerUser.UserId);
    }

    private async Task<int> CreateShippingMethodAsync(decimal baseCost)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DataLayer.Context.AppDbContext>();
        var method = new Application.Entities.ShippingMethod
        {
            Name = $"B68-{Guid.NewGuid():N}"[..20],
            Slug = $"b68-{Guid.NewGuid():N}"[..20],
            BaseCost = baseCost,
            IsActive = true
        };
        db.ShippingMethod.Add(method);
        await db.SaveChangesAsync();
        return method.ShippingMethodId;
    }
}