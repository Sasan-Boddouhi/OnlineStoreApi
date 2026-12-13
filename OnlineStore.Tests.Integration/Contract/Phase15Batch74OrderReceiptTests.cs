using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Return;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Contract;

/// <summary>
/// Batch 74 (N11 / FIN-08 / CEO-04): رسید غیررسمی سفارش با شمارهٔ ترتیبی، سرجمع/تخفیف/ارسال/کل صحیح،
/// فیلدهای VAT حاضر و صفر، alias خواندنی <c>invoices/*</c> و تغییر وضعیت به Cancelled/Credited هنگام لغو و مرجوعی.
/// </summary>
public class Phase15Batch74OrderReceiptTests : ControllerIntegrationTestBase
{
    public Phase15Batch74OrderReceiptTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task PaidMultiSellerOrder_HasSequentialReceipt_WithTrueBreakdownAndZeroVat_AndAliasesMatch()
    {
        var (buyerToken, _) = await RegisterBuyerAsync("b74buyer1");
        var (listing1, _) = await SeedListingAsync(price: 600_000m);
        var (listing2, _) = await SeedListingAsync(price: 400_000m);
        var shippingMethodId = await CreateShippingMethodAsync(25_000m);
        var couponCode = await CreateCouponAsync(discountPct: 10);

        // Seed a legacy pre-74 invoice with a high-water InvoiceId gap to verify the sequence starts strictly after max(InvoiceId).
        long preMaxInvoiceId;
        int legacyOrderId;
        int legacyInvoiceId;
        string legacyNumber = $"INV-LEGACY-{Guid.NewGuid():N}"[..20];
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var customer = await db.Customer.FirstAsync();
            var legacyOrder = new Order
            {
                CustomerId = customer.CustomerId,
                ShippingFullName = "Legacy",
                ShippingAddress = "Old St",
                ShippingPhoneNumber = "09120000001"
            };
            legacyOrder.Confirm();
            db.Order.Add(legacyOrder);
            await db.SaveChangesAsync();

            var legacyInv = new Invoice
            {
                OrderId = legacyOrder.OrderId,
                InvoiceNumber = legacyNumber,
                SubTotalAmount = 500_000m,
                TotalAmount = 500_000m
            };
            db.Invoice.Add(legacyInv);
            await db.SaveChangesAsync();

            legacyOrderId = legacyOrder.OrderId;
            legacyInvoiceId = legacyInv.InvoiceId;
            preMaxInvoiceId = await db.Invoice.MaxAsync(i => (long)i.InvoiceId);
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);

        (await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listing1, Quantity = 1 }))
            .EnsureSuccessStatusCode();
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listing2, Quantity = 1 }))
            .EnsureSuccessStatusCode();

        var order1 = await CheckoutAndPayAsync(shippingMethodId, couponCode);

        // Unauthorized check
        Client.DefaultRequestHeaders.Authorization = null;
        (await Client.GetAsync($"/api/v1/orders/{order1}/receipt")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Cross-tenant check returns 404 (does not leak order existence)
        var (otherToken, _) = await RegisterBuyerAsync("b74other");
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
        (await Client.GetAsync($"/api/v1/orders/{order1}/receipt")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner reads GET /api/v1/orders/{id}/receipt
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        var receiptResp = await Client.GetAsync($"/api/v1/orders/{order1}/receipt");
        receiptResp.StatusCode.Should().Be(HttpStatusCode.OK, await receiptResp.Content.ReadAsStringAsync());

        using var doc = JsonDocument.Parse(await receiptResp.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        var receiptNumber1 = root.GetProperty("receiptNumber").GetString()!;
        receiptNumber1.Should().MatchRegex(@"^RCP-[0-9]{8}$");
        var seq1 = ParseSequence(receiptNumber1);
        seq1.Should().BeGreaterThan(preMaxInvoiceId, "sequence must start strictly after highest existing InvoiceId");

        root.GetProperty("isOfficialInvoice").GetBoolean().Should().BeFalse();
        root.GetProperty("orderId").GetInt32().Should().Be(order1);
        root.GetProperty("orderNumber").GetString().Should().StartWith("OS");
        root.GetProperty("subTotalAmount").GetDecimal().Should().Be(1_000_000m);
        root.GetProperty("discountAmount").GetDecimal().Should().Be(100_000m);
        root.GetProperty("shippingAmount").GetDecimal().Should().Be(50_000m); // 2 sellers * 25,000
        root.GetProperty("vatRate").GetDecimal().Should().Be(0m);
        root.GetProperty("vatAmount").GetDecimal().Should().Be(0m);
        root.GetProperty("totalAmount").GetDecimal().Should().Be(950_000m);
        root.GetProperty("paidAmount").GetDecimal().Should().Be(950_000m);
        root.GetProperty("creditedAmount").GetDecimal().Should().Be(0m);
        root.GetProperty("status").GetString().Should().Be("Paid");
        root.GetProperty("paidAtUtc").ValueKind.Should().Be(JsonValueKind.String);
        root.GetProperty("paymentReference").GetString().Should().NotBeNullOrWhiteSpace();

        var groups = root.GetProperty("groups").EnumerateArray().ToList();
        groups.Should().HaveCount(2);
        groups.Sum(g => g.GetProperty("subTotal").GetDecimal()).Should().Be(1_000_000m);
        groups.Sum(g => g.GetProperty("shippingAmount").GetDecimal()).Should().Be(50_000m);
        groups.Sum(g => g.GetProperty("vatAmount").GetDecimal()).Should().Be(0m);

        // Read-only invoices/* aliases return the same receipt shape
        var invoiceId1 = root.GetProperty("invoiceId").GetInt32();
        var aliasByOrder = await Client.GetAsync($"/api/v1/invoices/by-order/{order1}");
        aliasByOrder.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var aliasDoc = JsonDocument.Parse(await aliasByOrder.Content.ReadAsStringAsync()))
        {
            aliasDoc.RootElement.GetProperty("receiptNumber").GetString().Should().Be(receiptNumber1);
            aliasDoc.RootElement.GetProperty("totalAmount").GetDecimal().Should().Be(950_000m);
        }

        var aliasById = await Client.GetAsync($"/api/v1/invoices/{invoiceId1}");
        aliasById.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var idDoc = JsonDocument.Parse(await aliasById.Content.ReadAsStringAsync()))
        {
            idDoc.RootElement.GetProperty("receiptNumber").GetString().Should().Be(receiptNumber1);
        }

        // Second order gets strictly next sequential number (seq1 + 1)
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listing1, Quantity = 1 }))
            .EnsureSuccessStatusCode();
        var order2 = await CheckoutAndPayAsync(shippingMethodId, couponCode: null);
        var receipt2Resp = await Client.GetAsync($"/api/v1/orders/{order2}/receipt");
        receipt2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc2 = JsonDocument.Parse(await receipt2Resp.Content.ReadAsStringAsync());
        var seq2 = ParseSequence(doc2.RootElement.GetProperty("receiptNumber").GetString()!);
        seq2.Should().Be(seq1 + 1);

        // Legacy invoice retains its historical number when read by admin
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await GetAdminTokenAsync());
        var legacyResp = await Client.GetAsync($"/api/v1/invoices/{legacyInvoiceId}");
        legacyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var legacyDoc = JsonDocument.Parse(await legacyResp.Content.ReadAsStringAsync());
        legacyDoc.RootElement.GetProperty("receiptNumber").GetString().Should().Be(legacyNumber);
        legacyDoc.RootElement.GetProperty("orderId").GetInt32().Should().Be(legacyOrderId);
    }

    [Fact]
    public async Task Cancellation_MarksUnpaidReceiptCancelled_AndReturnCreditsReceipt()
    {
        var (buyerToken, buyerUserId) = await RegisterBuyerAsync("b74cancel");
        var (listingId, sellerUserId) = await SeedListingAsync(price: 200_000m);
        var shippingMethodId = await CreateShippingMethodAsync(30_000m);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);

        // 1) Unpaid order where payment was initiated then customer cancels -> Cancelled
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listingId, Quantity = 1 }))
            .EnsureSuccessStatusCode();
        var unpaidOrderId = await CheckoutAndInitiateOnlyAsync(shippingMethodId);

        (await Client.PostAsync($"/api/v1/orders/{unpaidOrderId}/cancel", null)).EnsureSuccessStatusCode();

        var cancelledReceipt = await Client.GetAsync($"/api/v1/orders/{unpaidOrderId}/receipt");
        cancelledReceipt.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var cancelDoc = JsonDocument.Parse(await cancelledReceipt.Content.ReadAsStringAsync()))
        {
            cancelDoc.RootElement.GetProperty("status").GetString().Should().Be("Cancelled");
            cancelDoc.RootElement.GetProperty("cancelledAtUtc").ValueKind.Should().Be(JsonValueKind.String);
            cancelDoc.RootElement.GetProperty("creditedAmount").GetDecimal().Should().Be(0m);
        }

        // 2) Paid order delivered, partial return approved -> Credited for partial amount
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listingId, Quantity = 2 }))
            .EnsureSuccessStatusCode();
        var paidOrderId = await CheckoutAndPayAsync(shippingMethodId, couponCode: null);

        int groupId;
        int itemId;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var group = await db.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderId == paidOrderId);
            var item = await db.OrderItem.AsNoTracking().SingleAsync(i => i.OrderId == paidOrderId);
            groupId = group.OrderSellerGroupId;
            itemId = item.OrderItemId;

            var fake = (FakeCurrentUserService)scope.ServiceProvider.GetRequiredService<ICurrentUserService>();
            fake.CurrentUserId = sellerUserId;
            fake.CurrentUserRole = "Seller";
            var dashboard = scope.ServiceProvider.GetRequiredService<ISellerDashboardService>();
            await dashboard.ShipSellerGroupAsync(paidOrderId, groupId, new BusinessLogic.DTOs.Dashboard.ShipSellerGroupRequest
            {
                CarrierName = "Post",
                TrackingNumber = "B74-TRK"
            });
            await dashboard.DeliverSellerGroupAsync(paidOrderId, groupId);

            fake.CurrentUserId = buyerUserId;
            fake.CurrentUserRole = "Customer";
            var returnService = scope.ServiceProvider.GetRequiredService<IReturnRequestService>();
            var req = await returnService.CreateAsync(paidOrderId, new CreateReturnRequestDto
            {
                OrderSellerGroupId = groupId,
                Reason = "partial defect",
                Items = { new CreateReturnRequestItemDto { OrderItemId = itemId, Quantity = 1m } }
            });

            fake.CurrentUserId = sellerUserId;
            fake.CurrentUserRole = "Seller";
            await returnService.DecideAsync(req.ReturnRequestId, new DecideReturnRequestDto
            {
                Approved = true,
                Note = "approved partial return",
                Items = { new ReturnDecisionItemDto { ReturnRequestItemId = req.Items[0].ReturnRequestItemId, Restock = true } }
            });
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", buyerToken);
        var creditedReceipt = await Client.GetAsync($"/api/v1/orders/{paidOrderId}/receipt");
        creditedReceipt.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var creditDoc = JsonDocument.Parse(await creditedReceipt.Content.ReadAsStringAsync()))
        {
            creditDoc.RootElement.GetProperty("status").GetString().Should().Be("Credited");
            creditDoc.RootElement.GetProperty("creditedAmount").GetDecimal().Should().Be(200_000m);
            creditDoc.RootElement.GetProperty("creditedAtUtc").ValueKind.Should().Be(JsonValueKind.String);
            creditDoc.RootElement.GetProperty("totalAmount").GetDecimal().Should().Be(430_000m);
        }

        // 3) Admin full return on another paid order -> Credited for full TotalAmount
        (await Client.PostAsJsonAsync("/api/v1/carts/items", new { ListingId = listingId, Quantity = 1 }))
            .EnsureSuccessStatusCode();
        var adminReturnOrderId = await CheckoutAndPayAsync(shippingMethodId, couponCode: null);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var group = await db.OrderSellerGroup.AsNoTracking().SingleAsync(g => g.OrderId == adminReturnOrderId);
            var fake = (FakeCurrentUserService)scope.ServiceProvider.GetRequiredService<ICurrentUserService>();
            fake.CurrentUserId = sellerUserId;
            fake.CurrentUserRole = "Seller";
            await scope.ServiceProvider.GetRequiredService<ISellerDashboardService>().ShipSellerGroupAsync(
                adminReturnOrderId,
                group.OrderSellerGroupId,
                new BusinessLogic.DTOs.Dashboard.ShipSellerGroupRequest
                {
                    CarrierName = "Post",
                    TrackingNumber = "B74-ADMIN-TRK"
                });
        }

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await GetAdminTokenAsync());
        (await Client.PostAsync($"/api/v1/orders/{adminReturnOrderId}/deliver", null)).EnsureSuccessStatusCode();
        (await Client.PostAsync($"/api/v1/orders/{adminReturnOrderId}/return", null)).EnsureSuccessStatusCode();

        var fullReturnReceipt = await Client.GetAsync($"/api/v1/orders/{adminReturnOrderId}/receipt");
        fullReturnReceipt.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var fullDoc = JsonDocument.Parse(await fullReturnReceipt.Content.ReadAsStringAsync()))
        {
            fullDoc.RootElement.GetProperty("status").GetString().Should().Be("Credited");
            fullDoc.RootElement.GetProperty("creditedAmount").GetDecimal().Should().Be(230_000m);
            fullDoc.RootElement.GetProperty("creditedAtUtc").ValueKind.Should().Be(JsonValueKind.String);
        }
    }

    private static long ParseSequence(string receiptNumber)
    {
        var match = Regex.Match(receiptNumber, @"^RCP-(\d+)$");
        match.Success.Should().BeTrue($"unexpected receipt number format: {receiptNumber}");
        return long.Parse(match.Groups[1].Value);
    }

    private async Task<int> CheckoutAndPayAsync(int shippingMethodId, string? couponCode)
    {
        var orderId = await CheckoutAsync(shippingMethodId, couponCode);
        var initiate = await Client.PostAsJsonAsync("/api/v1/payments/initiate", new { OrderId = orderId });
        initiate.StatusCode.Should().Be(HttpStatusCode.OK, await initiate.Content.ReadAsStringAsync());
        var initDto = await initiate.Content.ReadFromJsonAsync<InitiatePaymentResultDto>(TestJson.Options);

        var verify = await Client.PostAsync($"/api/v1/payments/verify?authority={Uri.EscapeDataString(initDto!.Authority!)}", null);
        verify.StatusCode.Should().Be(HttpStatusCode.OK, await verify.Content.ReadAsStringAsync());
        return orderId;
    }

    private async Task<int> CheckoutAndInitiateOnlyAsync(int shippingMethodId)
    {
        var orderId = await CheckoutAsync(shippingMethodId, null);
        var initiate = await Client.PostAsJsonAsync("/api/v1/payments/initiate", new { OrderId = orderId });
        initiate.StatusCode.Should().Be(HttpStatusCode.OK, await initiate.Content.ReadAsStringAsync());
        return orderId;
    }

    private async Task<int> CheckoutAsync(int shippingMethodId, string? couponCode)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/carts/checkout")
        {
            Content = JsonContent.Create(new
            {
                ShippingFullName = "Batch74 Customer",
                ShippingAddress = "Tehran, Valiasr",
                ShippingPhoneNumber = "09120000000",
                ShippingMethodId = shippingMethodId,
                CouponCode = couponCode
            }, options: TestJson.Options)
        };
        req.Headers.Add("Idempotency-Key", $"b74-{Guid.NewGuid():N}");
        var resp = await Client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("orderId").GetInt32();
    }

    private async Task<(string Token, int UserId)> RegisterBuyerAsync(string tag)
    {
        var phone = $"0915{Random.Shared.Next(1000000, 9999999):D7}";
        var resp = await Client.PostRegisterWithVerifiedPhoneAsync(Factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = tag,
            LastName = "User",
            DeviceId = $"{tag}-{Guid.NewGuid():N}",
            DateOfBirth = "1370/01/01"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync());
        var auth = await resp.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);
        return (auth!.AccessToken, auth.User.UserId);
    }

    private async Task<(int ListingId, int SellerUserId)> SeedListingAsync(decimal price)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sellerUser = new User
        {
            FirstName = "B74",
            LastName = "Seller",
            PhoneNumber = $"0916{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
        db.User.Add(sellerUser);
        await db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = sellerUser.UserId,
            StoreName = $"B74Shop-{Guid.NewGuid():N}"[..30],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        db.Seller.Add(seller);

        var product = new Product
        {
            Name = $"B74Prod-{Guid.NewGuid():N}"[..30],
            SubcategoryId = 1,
            Unit = UnitOfMeasurement.Piece,
            IsActive = true
        };
        db.Product.Add(product);
        await db.SaveChangesAsync();

        var variant = new ProductVariant
        {
            ProductId = product.ProductId,
            Name = "Default",
            IsActive = true
        };
        db.ProductVariant.Add(variant);
        await db.SaveChangesAsync();

        var listing = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = price,
            Status = SellerProductStatus.Active
        };
        db.SellerProduct.Add(listing);
        await db.SaveChangesAsync();

        var warehouse = await db.Warehouse.FirstAsync(w => w.SellerId == null);
        db.Inventory.Add(new Inventory(listing.ListingId, warehouse.WarehouseId, 20m));
        await db.SaveChangesAsync();

        return (listing.ListingId, sellerUser.UserId);
    }

    private async Task<int> CreateShippingMethodAsync(decimal baseCost)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var method = new ShippingMethod
        {
            Name = $"B74Ship-{Guid.NewGuid():N}"[..20],
            Slug = $"b74ship-{Guid.NewGuid():N}"[..20],
            BaseCost = baseCost,
            IsActive = true
        };
        db.ShippingMethod.Add(method);
        await db.SaveChangesAsync();
        return method.ShippingMethodId;
    }

    private async Task<string> CreateCouponAsync(decimal discountPct)
    {
        var code = $"B74CPN-{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Coupon.Add(new Coupon
        {
            Code = code,
            DiscountType = CouponDiscountType.Percentage,
            DiscountPercentage = discountPct,
            IsActive = true,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(30)
        });
        await db.SaveChangesAsync();
        return code;
    }
}
