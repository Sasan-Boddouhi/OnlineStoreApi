using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Entities;
using BusinessLogic.DTOs.Coupon;
using BusinessLogic.DTOs.Shared;
using FluentAssertions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Batch 89 (FP 34) — تست‌های HTTP کنترلر کوپن‌ها با بررسی بدنه و دسترسی‌ها.</summary>
public class CouponsControllerIntegrationTests : ControllerIntegrationTestBase
{
    public CouponsControllerIntegrationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task GetAll_Unauthorized_Returns401()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var response = await Client.GetAsync("/api/v1/coupons");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("UNAUTHENTICATED");
    }

    [Fact]
    public async Task GetAll_Customer_Returns403()
    {
        var token = await RegisterAndGetTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.GetAsync("/api/v1/coupons");
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("FORBIDDEN");
    }

    [Fact]
    public async Task CrudAndUsage_Admin_RoundTripsBodies()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var code = $"B89-{Guid.NewGuid():N}"[..14].ToUpperInvariant();
        var createResp = await Client.PostAsJsonAsync("/api/v1/coupons", new CreateCouponDto
        {
            Code = code,
            DiscountType = CouponDiscountType.FixedAmount,
            FixedAmount = 50_000m,
            UsageLimit = 10,
            IsActive = true
        }, TestJson.Options);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await createResp.Content.ReadFromJsonAsync<CouponDto>(TestJson.Options);
        created.Should().NotBeNull();
        created!.CouponId.Should().BeGreaterThan(0);
        created.Code.Should().Be(code);
        created.DiscountType.Should().Be(CouponDiscountType.FixedAmount);
        created.FixedAmount.Should().Be(50_000m);
        created.UsageLimit.Should().Be(10);

        // GET by id
        var getResp = await Client.GetAsync($"/api/v1/coupons/{created.CouponId}");
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = await getResp.Content.ReadFromJsonAsync<CouponDto>(TestJson.Options);
        fetched.Should().NotBeNull();
        fetched!.CouponId.Should().Be(created.CouponId);
        fetched.Code.Should().Be(code);

        // GET paged list
        var listResp = await Client.GetAsync("/api/v1/coupons?pageNumber=1&pageSize=20");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = await listResp.Content.ReadFromJsonAsync<PagedResult<CouponDto>>(TestJson.Options);
        page.Should().NotBeNull();
        page!.Items.Should().Contain(c => c.CouponId == created.CouponId && c.Code == code);

        // GET usage
        var usageResp = await Client.GetAsync($"/api/v1/coupons/{created.CouponId}/usage");
        usageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var usage = await usageResp.Content.ReadFromJsonAsync<PagedResult<CouponUsageDto>>(TestJson.Options);
        usage.Should().NotBeNull();
        usage!.TotalCount.Should().Be(0);
        usage.Items.Should().BeEmpty();

        // PUT update
        var updateResp = await Client.PutAsJsonAsync($"/api/v1/coupons/{created.CouponId}", new UpdateCouponDto
        {
            Code = code,
            DiscountType = CouponDiscountType.Percentage,
            DiscountPercentage = 15m,
            UsageLimit = 25,
            IsActive = true
        }, TestJson.Options);
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResp.Content.ReadFromJsonAsync<CouponDto>(TestJson.Options);
        updated.Should().NotBeNull();
        updated!.DiscountType.Should().Be(CouponDiscountType.Percentage);
        updated.DiscountPercentage.Should().Be(15m);
        updated.UsageLimit.Should().Be(25);

        // DELETE
        var deleteResp = await Client.DeleteAsync($"/api/v1/coupons/{created.CouponId}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 404 for nonexistent id
        var missingResp = await Client.GetAsync("/api/v1/coupons/999999");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
