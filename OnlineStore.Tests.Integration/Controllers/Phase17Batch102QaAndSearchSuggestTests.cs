using Application.Entities;
using BusinessLogic.DTOs.Brand;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Qa;
using BusinessLogic.DTOs.Search;
using BusinessLogic.DTOs.Shared;
using FluentAssertions;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Phase 17 (Batch 102) — تست‌های یکپارچهٔ پرسش و پاسخ کالا (Q&amp;A) و جست‌وجوی پیشنهادی لحظه‌ای (Autocomplete).</summary>
public class Phase17Batch102QaAndSearchSuggestTests : ControllerIntegrationTestBase
{
    public Phase17Batch102QaAndSearchSuggestTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task SearchSuggest_MatchesPersianNormalizedCategoriesBrandsAndProducts()
    {
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var suffix = Guid.NewGuid().ToString("N")[..6];

        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"کفش ورزشی {suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);

        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"کتانی-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);

        var brand = await (await Client.PostAsJsonAsync("/api/v1/brands", new CreateBrandDto
        {
            Name = $"کیان اسپرت {suffix}",
            Slug = $"kian-sport-{suffix}",
            IsActive = true
        }, TestJson.Options)).Content.ReadFromJsonAsync<BrandDto>(TestJson.Options);

        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"کتانی کیان مدل دویدن {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId,
            BrandId = brand!.BrandId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        // Search using Arabic ي and ك — must match Persian ی and ک!
        Client.DefaultRequestHeaders.Authorization = null;
        var suggest = await Client.GetFromJsonAsync<SearchSuggestionsDto>(
            $"/api/v1/search/suggest?q={Uri.EscapeDataString("كيان")}", TestJson.Options);
        suggest.Should().NotBeNull();
        suggest!.Brands.Should().Contain(b => b.BrandId == brand.BrandId);
        suggest.Products.Should().Contain(p => p.ProductId == prod!.ProductId);

        var catSuggest = await Client.GetFromJsonAsync<SearchSuggestionsDto>(
            $"/api/v1/search/suggest?q={Uri.EscapeDataString("كفش")}", TestJson.Options);
        catSuggest!.Categories.Should().Contain(c => c.CategoryId == cat.ProductCategoryId);
    }

    [Fact]
    public async Task ProductQa_CustomerAsk_AdminModerate_OfficialAnswer_AndHelpfulVote()
    {
        var adminToken = await GetAdminTokenAsync();
        var customerToken = await RegisterAndGetTokenAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6];

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var cat = await (await Client.PostAsJsonAsync("/api/v1/categories",
            new CreateProductCategoryDto { Name = $"Cat-B102-{suffix}" }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductCategoryDto>(TestJson.Options);
        var sub = await (await Client.PostAsJsonAsync("/api/v1/subcategories",
            new CreateProductSubcategoryDto { SubcategoryName = $"Sub-B102-{suffix}", CategoryId = cat!.ProductCategoryId }, TestJson.Options))
            .Content.ReadFromJsonAsync<ProductSubcategoryDto>(TestJson.Options);
        var prod = await (await Client.PostAsJsonAsync("/api/v1/products", new CreateProductDto
        {
            Name = $"پلیور پشمی {suffix}",
            Unit = UnitOfMeasurement.Piece,
            SubcategoryId = sub!.SubcategoryId,
            CategoryId = cat.ProductCategoryId
        }, TestJson.Options)).Content.ReadFromJsonAsync<ProductDto>(TestJson.Options);

        // 1) Customer asks a question -> starts as Pending, hidden from public list
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var askResp = await Client.PostAsJsonAsync($"/api/v1/products/{prod!.ProductId}/questions",
            new CreateProductQuestionDto { Body = "آیا این پلیور بعد از شست‌وشو آب می‌رود؟" }, TestJson.Options);
        askResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var question = (await askResp.Content.ReadFromJsonAsync<ProductQuestionDto>(TestJson.Options))!;
        question.Status.Should().Be(ReviewStatus.Pending);

        Client.DefaultRequestHeaders.Authorization = null;
        var publicBefore = await Client.GetFromJsonAsync<PagedResult<ProductQuestionDto>>(
            $"/api/v1/products/{prod.ProductId}/questions", TestJson.Options);
        publicBefore!.Items.Should().BeEmpty();

        // 2) Admin approves question and posts an official answer (auto-approved with IsOfficial=true)
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var modResp = await Client.PostAsJsonAsync($"/api/v1/admin/questions/{question.ProductQuestionId}/moderate",
            new ModerateQaDto { Approved = true }, TestJson.Options);
        modResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var ansResp = await Client.PostAsJsonAsync($"/api/v1/questions/{question.ProductQuestionId}/answers",
            new CreateProductAnswerDto { Body = "خیر، با آب سرد شسته شود تغییر سایز ندارد." }, TestJson.Options);
        ansResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var answer = (await ansResp.Content.ReadFromJsonAsync<ProductAnswerDto>(TestJson.Options))!;
        answer.IsOfficial.Should().BeTrue();
        answer.Status.Should().Be(ReviewStatus.Approved);

        // 3) Customer votes helpful -> public list shows question + official answer with HelpfulCount=1
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", customerToken);
        var helpfulResp = await Client.PostAsync($"/api/v1/answers/{answer.ProductAnswerId}/helpful", null);
        helpfulResp.StatusCode.Should().Be(HttpStatusCode.OK);

        Client.DefaultRequestHeaders.Authorization = null;
        var publicAfter = await Client.GetFromJsonAsync<PagedResult<ProductQuestionDto>>(
            $"/api/v1/products/{prod.ProductId}/questions", TestJson.Options);
        publicAfter!.Items.Should().ContainSingle(q => q.ProductQuestionId == question.ProductQuestionId);
        publicAfter.Items[0].Answers.Should().ContainSingle(a =>
            a.ProductAnswerId == answer.ProductAnswerId && a.IsOfficial && a.HelpfulCount == 1);
    }
}