using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BusinessLogic.DTOs.Shipping;
using FluentAssertions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Batch 89 (FP 34) — تست‌های HTTP کنترلر روش‌های ارسال با بررسی بدنه و دسترسی‌ها.</summary>
public class ShippingMethodsControllerIntegrationTests : ControllerIntegrationTestBase
{
    public ShippingMethodsControllerIntegrationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task Create_Unauthorized_Returns401()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var response = await Client.PostAsJsonAsync("/api/v1/shipping-methods", new CreateShippingMethodDto
        {
            Name = "UnauthShip",
            Slug = "unauth-ship",
            BaseCost = 30_000m,
            CostPerKg = 5_000m,
            EstimatedDays = 2
        });
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Create_Customer_Returns403()
    {
        var token = await RegisterAndGetTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.PostAsJsonAsync("/api/v1/shipping-methods", new CreateShippingMethodDto
        {
            Name = "CustShip",
            Slug = "cust-ship",
            BaseCost = 30_000m,
            CostPerKg = 5_000m,
            EstimatedDays = 2
        });
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CrudAndAnonymousReads_ReturnExpectedBodies()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var createResp = await Client.PostAsJsonAsync("/api/v1/shipping-methods", new CreateShippingMethodDto
        {
            Name = $"Express-{suffix}",
            Slug = $"express-{suffix}",
            CarrierName = "Tipax",
            BaseCost = 45_000m,
            CostPerKg = 10_000m,
            EstimatedDays = 2,
            IsActive = true
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await createResp.Content.ReadFromJsonAsync<ShippingMethodDto>(TestJson.Options);
        created.Should().NotBeNull();
        created!.ShippingMethodId.Should().BeGreaterThan(0);
        created.Name.Should().Be($"Express-{suffix}");
        created.BaseCost.Should().Be(45_000m);
        created.EstimatedDays.Should().Be(2);

        // Anonymous GET all + GET by id
        Client.DefaultRequestHeaders.Authorization = null;
        var listResp = await Client.GetAsync("/api/v1/shipping-methods");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var methods = await listResp.Content.ReadFromJsonAsync<List<ShippingMethodDto>>(TestJson.Options);
        methods.Should().NotBeNull();
        methods!.Should().Contain(m => m.ShippingMethodId == created.ShippingMethodId && m.BaseCost == 45_000m);

        var getResp = await Client.GetAsync($"/api/v1/shipping-methods/{created.ShippingMethodId}");
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = await getResp.Content.ReadFromJsonAsync<ShippingMethodDto>(TestJson.Options);
        fetched.Should().NotBeNull();
        fetched!.CarrierName.Should().Be("Tipax");

        // PUT update as admin
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var updateResp = await Client.PutAsJsonAsync($"/api/v1/shipping-methods/{created.ShippingMethodId}", new UpdateShippingMethodDto
        {
            Name = $"ExpressUpd-{suffix}",
            Slug = $"express-upd-{suffix}",
            CarrierName = "Post",
            BaseCost = 60_000m,
            CostPerKg = 12_000m,
            EstimatedDays = 1,
            IsActive = true
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResp.Content.ReadFromJsonAsync<ShippingMethodDto>(TestJson.Options);
        updated.Should().NotBeNull();
        updated!.BaseCost.Should().Be(60_000m);
        updated.CarrierName.Should().Be("Post");
        updated.EstimatedDays.Should().Be(1);

        // DELETE as admin
        var deleteResp = await Client.DeleteAsync($"/api/v1/shipping-methods/{created.ShippingMethodId}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 404 for unknown id
        var missingResp = await Client.GetAsync("/api/v1/shipping-methods/999999");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
