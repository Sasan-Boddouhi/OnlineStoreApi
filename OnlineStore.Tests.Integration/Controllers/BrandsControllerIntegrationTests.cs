using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BusinessLogic.DTOs.Brand;
using FluentAssertions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Batch 89 (FP 34) — تست‌های HTTP کنترلر برندها با بررسی بدنه و دسترسی‌ها.</summary>
public class BrandsControllerIntegrationTests : ControllerIntegrationTestBase
{
    public BrandsControllerIntegrationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task Create_Unauthorized_Returns401()
    {
        Client.DefaultRequestHeaders.Authorization = null;
        var response = await Client.PostAsJsonAsync("/api/v1/brands", new CreateBrandDto
        {
            Name = "UnauthBrand",
            Slug = "unauth-brand"
        });
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Create_Customer_Returns403()
    {
        var token = await RegisterAndGetTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await Client.PostAsJsonAsync("/api/v1/brands", new CreateBrandDto
        {
            Name = "CustBrand",
            Slug = "cust-brand"
        });
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CrudAndAnonymousReads_ReturnExpectedBodies()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var createResp = await Client.PostAsJsonAsync("/api/v1/brands", new CreateBrandDto
        {
            Name = $"Brand-{suffix}",
            Slug = $"brand-{suffix}",
            LogoUrl = "https://cdn.example.test/brand.png",
            IsActive = true
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await createResp.Content.ReadFromJsonAsync<BrandDto>(TestJson.Options);
        created.Should().NotBeNull();
        created!.BrandId.Should().BeGreaterThan(0);
        created.Name.Should().Be($"Brand-{suffix}");
        created.Slug.Should().Be($"brand-{suffix}");
        created.IsActive.Should().BeTrue();

        // Anonymous GET all + GET by id
        Client.DefaultRequestHeaders.Authorization = null;
        var listResp = await Client.GetAsync("/api/v1/brands");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var brands = await listResp.Content.ReadFromJsonAsync<List<BrandDto>>(TestJson.Options);
        brands.Should().NotBeNull();
        brands!.Should().Contain(b => b.BrandId == created.BrandId && b.Slug == created.Slug);

        var getResp = await Client.GetAsync($"/api/v1/brands/{created.BrandId}");
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = await getResp.Content.ReadFromJsonAsync<BrandDto>(TestJson.Options);
        fetched.Should().NotBeNull();
        fetched!.Name.Should().Be(created.Name);

        // PUT update as admin
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var updateResp = await Client.PutAsJsonAsync($"/api/v1/brands/{created.BrandId}", new UpdateBrandDto
        {
            Name = $"BrandUpd-{suffix}",
            Slug = $"brand-upd-{suffix}",
            LogoUrl = "https://cdn.example.test/brand2.png",
            IsActive = true
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResp.Content.ReadFromJsonAsync<BrandDto>(TestJson.Options);
        updated.Should().NotBeNull();
        updated!.Name.Should().Be($"BrandUpd-{suffix}");
        updated.Slug.Should().Be($"brand-upd-{suffix}");

        // DELETE as admin
        var deleteResp = await Client.DeleteAsync($"/api/v1/brands/{created.BrandId}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 404 for unknown id
        var missingResp = await Client.GetAsync("/api/v1/brands/999999");
        missingResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
