using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Entities;
using BusinessLogic.DTOs.Shared;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Batch 59 (F-34, API-09, BE-06): every list returns <see cref="PagedResult{T}"/> and page 2 is addressable.
/// Before this batch the endpoints returned a bare JSON array, so a body without "items" failed these tests.
/// </summary>
public class PagingContractIntegrationTests : ControllerIntegrationTestBase
{
    public PagingContractIntegrationTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Theory]
    [InlineData("/api/v1/coupons")]
    [InlineData("/api/v1/sellers")]
    [InlineData("/api/v1/seller-payouts")]
    [InlineData("/api/v1/warehouses")]
    public async Task AdminList_ReturnsPagedResult_WithDefaultPageSize(string url)
    {
        await AuthorizeAsAdminAsync();

        var response = await Client.GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var page = await response.Content.ReadFromJsonAsync<PagedResult<JsonElement>>(TestJson.Options);
        page.Should().NotBeNull();
        page!.PageNumber.Should().Be(1);
        page.PageSize.Should().Be(20);
        page.TotalCount.Should().BeGreaterThanOrEqualTo(page.Items.Count);
    }

    [Theory]
    [InlineData("/api/v1/coupons")]
    [InlineData("/api/v1/sellers")]
    [InlineData("/api/v1/seller-payouts")]
    [InlineData("/api/v1/warehouses")]
    public async Task AdminList_PageTwo_IsHonoured(string url)
    {
        await AuthorizeAsAdminAsync();

        var response = await Client.GetAsync($"{url}?pageNumber=2&pageSize=5");

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var page = await response.Content.ReadFromJsonAsync<PagedResult<JsonElement>>(TestJson.Options);
        page.Should().NotBeNull();
        page!.PageNumber.Should().Be(2);
        page.PageSize.Should().Be(5);
        page.TotalCount.Should().BeGreaterThanOrEqualTo(page.Items.Count);
    }

    [Fact]
    public async Task AnonymousListings_ReturnPagedResult_AndNeverContainDraft()
    {
        var (_, activeListingId, draftListingId) = await SeedSellerWithDraftAndActiveListingsAsync();

        var response = await Client.GetAsync($"/api/v1/listings?pageNumber=1&pageSize=100");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = await response.Content.ReadFromJsonAsync<PagedResult<JsonElement>>(TestJson.Options);
        page.Should().NotBeNull();
        page!.PageSize.Should().Be(100);
        page.TotalCount.Should().BeGreaterThanOrEqualTo(page.Items.Count);

        var listingIds = page.Items
            .Select(i => i.GetProperty("listingId").GetInt32())
            .ToList();
        listingIds.Should().Contain(activeListingId);
        listingIds.Should().NotContain(draftListingId);
    }

    private async Task AuthorizeAsAdminAsync()
    {
        var token = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<(int SellerId, int ActiveListingId, int DraftListingId)> SeedSellerWithDraftAndActiveListingsAsync()
    {
        var db = GetService<AppDbContext>();

        var user = new User
        {
            FirstName = "Page",
            LastName = "Seller",
            PhoneNumber = $"0912{Random.Shared.Next(1000000, 9999999):D7}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.User.Add(user);
        await db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = user.UserId,
            StoreName = "PageStore-" + Guid.NewGuid().ToString("N")[..8],
            Status = SellerStatus.Approved,
            IsActive = true
        };
        db.Seller.Add(seller);
        await db.SaveChangesAsync();

        var subcategoryId = (await db.ProductSubcategory.FirstAsync()).SubcategoryId;
        var product = new Product
        {
            Name = "PageProduct-" + Guid.NewGuid().ToString("N")[..8],
            Price = 100,
            SubcategoryId = subcategoryId,
            Unit = UnitOfMeasurement.Piece
        };
        db.Product.Add(product);
        await db.SaveChangesAsync();

        var variant = new ProductVariant
        {
            ProductId = product.ProductId,
            Name = "Default",
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..10]
        };
        db.ProductVariant.Add(variant);
        await db.SaveChangesAsync();

        // (SellerId, VariantId) is unique, so the draft listing needs its own variant.
        var draftVariant = new ProductVariant
        {
            ProductId = product.ProductId,
            Name = "Draft",
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..10]
        };
        db.ProductVariant.Add(draftVariant);
        await db.SaveChangesAsync();

        var active = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = variant.VariantId,
            Price = 100,
            Status = SellerProductStatus.Active
        };
        var draft = new SellerProduct
        {
            SellerId = seller.SellerId,
            VariantId = draftVariant.VariantId,
            Price = 90,
            Status = SellerProductStatus.Draft
        };
        db.SellerProduct.AddRange(active, draft);
        await db.SaveChangesAsync();

        return (seller.SellerId, active.ListingId, draft.ListingId);
    }
}