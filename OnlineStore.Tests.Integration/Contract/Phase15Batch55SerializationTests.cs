using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Application.Entities;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Payment;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Contract;

/// <summary>
/// Batch 55 (API-01، API-02، API-03، API-07، API-13) — قرارداد سریال‌سازی:
/// تاریخ ISO-8601 با Z و همیشه UTC، enum رشته‌ای در هر دو جهت، و مبلغ صحیح ریال.
/// </summary>
public class Phase15Batch55SerializationTests : ControllerIntegrationTestBase
{
    public Phase15Batch55SerializationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    private JsonSerializerOptions ServerJson =>
        GetService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;

    private async Task AuthAsAdminAsync() =>
        Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await GetAdminTokenAsync());

    private static StringContent Json(string body) =>
        new(body, Encoding.UTF8, "application/json");

    // ==================== تاریخ ====================

    [Fact]
    public async Task DateTimeReadFromTheDatabase_HasUtcKind()
    {
        var db = GetService<AppDbContext>();
        var coupon = new Coupon
        {
            Code = $"B55-{Guid.NewGuid():N}"[..30],
            DiscountPercentage = 10,
            ExpiresAtUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified)
        };
        db.Coupon.Add(coupon);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reloaded = await db.Coupon.AsNoTracking().SingleAsync(c => c.CouponId == coupon.CouponId);

        reloaded.ExpiresAtUtc!.Value.Kind.Should().Be(DateTimeKind.Utc);
        reloaded.ExpiresAtUtc.Value.Should().Be(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
    }

    [Fact]
    public void OrderDto_WritesTheUtcMarkerAndWholeRial()
    {
        var dto = new OrderDto
        {
            OrderId = 1,
            OrderDate = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified),
            TotalAmount = 1_500_000.00m,
            Status = OrderStatus.Processing,
            ShippingFullName = "Buyer",
            ShippingAddress = "Tehran",
            ShippingPhoneNumber = "09120000000",
            ShippingCost = 0,
            DiscountAmount = 0
        };

        var json = JsonSerializer.Serialize(dto, ServerJson);

        json.Should().Contain("\"orderDate\":\"2026-01-02T03:04:05.0000000Z\"");
        json.Should().Contain("\"totalAmount\":1500000");
        json.Should().NotContain("1500000.00");
        json.Should().Contain("\"status\":\"Processing\"");
    }

    [Fact]
    public void PaymentDto_WritesEnumsAsPascalCaseStrings()
    {
        var dto = new PaymentDto
        {
            PaymentId = 1,
            InvoiceId = 1,
            Amount = 100_000,
            PaymentDate = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            State = PaymentState.Pending,
            Gateway = PaymentGatewayType.Zarinpal,
            LastStateChangedAtUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)
        };

        var json = JsonSerializer.Serialize(dto, ServerJson);

        json.Should().Contain("\"state\":\"Pending\"");
        json.Should().Contain("\"gateway\":\"Zarinpal\"");
        json.Should().Contain("\"amount\":100000");
    }

    // ==================== ورودی enum و پول ====================

    [Fact]
    public async Task Request_AcceptsTheEnumName_AndRejectsTheNumber()
    {
        await AuthAsAdminAsync();
        var name = $"B55-{Guid.NewGuid():N}";

        var named = await Client.PostAsync("/api/v1/products", Json(
            $$"""{"name":"{{name}}","price":10000,"subcategoryId":1,"unit":"Piece"}"""));

        named.StatusCode.Should().Be(HttpStatusCode.Created, await named.Content.ReadAsStringAsync());

        var numbered = await Client.PostAsync("/api/v1/products", Json(
            $$"""{"name":"{{name}}-2","price":10000,"subcategoryId":1,"unit":0}"""));

        numbered.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, await numbered.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Request_RejectsFractionalMoney()
    {
        await AuthAsAdminAsync();

        var response = await Client.PostAsync("/api/v1/coupons", Json(
            $$"""{"code":"B55-{{Guid.NewGuid():N}}" ,"discountPercentage":10,"maxDiscountAmount":1000.5,"isActive":true}"""));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, await response.Content.ReadAsStringAsync());
    }

    // ==================== معماری ====================

    [Fact]
    public void NoControllerActionExposesAnEntityType()
    {
        var controllers = typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract);

        var offenders = new List<string>();

        foreach (var action in controllers.SelectMany(t =>
                     t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)))
        {
            var returned = Unwrap(action.ReturnType);
            if (returned?.Namespace == "Application.Entities")
                offenders.Add($"{action.DeclaringType!.Name}.{action.Name} returns {returned.Name}");

            foreach (var parameter in action.GetParameters())
                if (parameter.ParameterType.Namespace == "Application.Entities")
                    offenders.Add($"{action.DeclaringType!.Name}.{action.Name} takes {parameter.ParameterType.Name}");

            foreach (var produces in action.GetCustomAttributes<ProducesResponseTypeAttribute>())
                if (Unwrap(produces.Type)?.Namespace == "Application.Entities")
                    offenders.Add($"{action.DeclaringType!.Name}.{action.Name} documents {Unwrap(produces.Type)!.Name}");
        }

        offenders.Should().BeEmpty("no controller action may expose an Application.Entities type on the wire");
    }

    private static Type? Unwrap(Type type)
    {
        while (true)
        {
            if (type == typeof(void) || type == typeof(Task) || type == typeof(IActionResult))
                return null;

            if (type.IsGenericType)
            {
                var definition = type.GetGenericTypeDefinition();
                if (definition == typeof(Task<>) || definition == typeof(ActionResult<>)
                    || definition == typeof(ValueTask<>) || definition == typeof(ValueTask<>))
                {
                    type = type.GetGenericArguments()[0];
                    continue;
                }
            }

            return type;
        }
    }
}