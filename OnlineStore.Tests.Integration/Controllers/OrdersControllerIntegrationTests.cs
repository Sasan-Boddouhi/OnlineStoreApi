using Application.Entities;
using BusinessLogic.DTOs.Order;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

public class OrdersControllerIntegrationTests : ControllerIntegrationTestBase
{
    public OrdersControllerIntegrationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GetOrders_Authenticated_ReturnsOk()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.GetAsync("/api/v1/orders");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var orders = await response.Content.ReadFromJsonAsync<BusinessLogic.DTOs.Shared.PagedResult<OrderDto>>(TestJson.Options);
        orders.Should().NotBeNull();
        // Batch 59: default paging contract.
        orders!.PageNumber.Should().Be(1);
        orders.PageSize.Should().Be(20);
        orders.TotalCount.Should().BeGreaterThanOrEqualTo(orders.Items.Count);
    }

    [Fact]
    public async Task GetOrders_Unauthenticated_ReturnsUnauthorized()
    {
        var response = await Client.GetAsync("/api/v1/orders");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetOrderById_ExistingOwnedOrder_ReturnsOk()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var db = GetService<AppDbContext>();
        var admin = await db.User.FirstAsync(u => u.PhoneNumber == "09123456789");

        var customer = await db.Customer.FirstOrDefaultAsync(c => c.UserId == admin.UserId);
        if (customer is null)
        {
            customer = new Customer { UserId = admin.UserId };
            db.Customer.Add(customer);
            await db.SaveChangesAsync();
        }

        var order = new Order
        {
            CustomerId = customer.CustomerId,
            ShippingFullName = "Integration Test",
            ShippingAddress = "Test Address",
            ShippingPhoneNumber = "09120000000"
        };
        db.Order.Add(order);
        await db.SaveChangesAsync();

        var response = await Client.GetAsync($"/api/v1/orders/{order.OrderId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var details = await response.Content.ReadFromJsonAsync<OrderDetailsDto>(TestJson.Options);
        details.Should().NotBeNull();
        details!.OrderId.Should().Be(order.OrderId);
    }

    [Fact]
    public async Task GetOrderById_NonOwnedOrder_ReturnsNotFound()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.GetAsync("/api/v1/orders/2");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetOrderById_NonExistingOrder_ReturnsNotFound()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.GetAsync("/api/v1/orders/99999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CancelOrder_OwnedPendingOrder_ReturnsOk()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var db = GetService<AppDbContext>();
        var admin = await db.User.FirstAsync(u => u.PhoneNumber == "09123456789");

        var customer = await db.Customer.FirstOrDefaultAsync(c => c.UserId == admin.UserId);
        if (customer is null)
        {
            customer = new Customer { UserId = admin.UserId };
            db.Customer.Add(customer);
            await db.SaveChangesAsync();
        }

        var order = new Order
        {
            CustomerId = customer.CustomerId,
            ShippingFullName = "Integration Test Cancel",
            ShippingAddress = "Test Address",
            ShippingPhoneNumber = "09120000000"
        };
        db.Order.Add(order);
        await db.SaveChangesAsync();

        var response = await Client.PostAsync($"/api/v1/orders/{order.OrderId}/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);
        result.Should().NotBeNull();
        result!.Status.Should().Be(OrderStatus.Cancelled);
    }

    [Fact]
    public async Task CancelOrder_NonOwnedOrder_ReturnsNotFound()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.PostAsync("/api/v1/orders/99999/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ReturnOrder_DeliveredOrder_ReturnsOk()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var db = GetService<AppDbContext>();
        var admin = await db.User.FirstAsync(u => u.PhoneNumber == "09123456789");

        var customer = await db.Customer.FirstOrDefaultAsync(c => c.UserId == admin.UserId);
        if (customer is null)
        {
            customer = new Customer { UserId = admin.UserId };
            db.Customer.Add(customer);
            await db.SaveChangesAsync();
        }

        var order = new Order
        {
            CustomerId = customer.CustomerId,
            ShippingFullName = "Integration Test",
            ShippingAddress = "Test Address",
            ShippingPhoneNumber = "09120000000"
        };
        order.Confirm();
        order.MarkDelivered();
        db.Order.Add(order);
        await db.SaveChangesAsync();

        var response = await Client.PostAsync($"/api/v1/orders/{order.OrderId}/return", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<OrderDto>(TestJson.Options);
        result.Should().NotBeNull();
        result!.Status.Should().Be(OrderStatus.Returned);
    }
}