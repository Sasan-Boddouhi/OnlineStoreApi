using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Entities;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Payout;
using BusinessLogic.DTOs.Seller;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>
/// Batch 50 (CEO-03) — احراز هویت فروشنده (KYC)، حساب بانکی و نمایش عمومی.
///  • ارسال مدارک فقط با کد ملی/شناسهٔ شرکت، تلفن معتبر و شبای mod-97 درست.
///  • تأیید ادمین حساب را وارسی می‌کند؛ تسویه بدون حساب وارسی‌شده 409 SELLER_BANK_ACCOUNT_REQUIRED.
///  • نمای عمومی هیچ شناسهٔ کاربر/KYC/بانکی ندارد و فروشندهٔ غیرتأییدشده 404 است.
/// </summary>
public class Phase15Batch50SellerKycTests : ControllerIntegrationTestBase
{
    private const string ValidSheba = "IR820540102680020817909002";

    public Phase15Batch50SellerKycTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task SubmitKyc_ThenAdminApproves_VerifiesBankAccount_AndSellerBecomesApproved()
    {
        var (token, sellerId) = await CreateSellerForCurrentUserAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var submit = await Client.PutAsJsonAsync("/api/v1/sellers/me/kyc", new SubmitSellerKycDto
        {
            LegalType = SellerLegalType.Person,
            NationalId = "0499370899",
            EconomicCode = "123456789012",
            BusinessPhone = "+98 912 123 4567",
            Sheba = ValidSheba.ToLowerInvariant(),
            BankAccountHolderName = "Sasan Boddouhi"
        }, TestJson.Options);

        submit.StatusCode.Should().Be(HttpStatusCode.OK);
        var pending = await submit.Content.ReadFromJsonAsync<SellerDto>(TestJson.Options);
        pending!.KycStatus.Should().Be(SellerKycStatus.Pending);
        pending.BankAccount!.IsVerified.Should().BeFalse();
        pending.BusinessPhone.Should().Be("09121234567", "همان نرمال‌ساز مشترک شماره");

        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var approve = await Client.PostAsJsonAsync(
            $"/api/v1/sellers/{sellerId}/approve", new SellerKycDecisionDto { Reason = "مدارک کامل بود" }, TestJson.Options);

        approve.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await approve.Content.ReadFromJsonAsync<SellerDto>(TestJson.Options);
        approved!.KycStatus.Should().Be(SellerKycStatus.Approved);
        approved.Status.Should().Be(SellerStatus.Approved);
        approved.BankAccount!.IsVerified.Should().BeTrue();
        approved.BankAccount.VerifiedAtUtc.Should().NotBeNull();
        approved.KycReviewedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task SubmitKyc_WithAnInvalidSheba_Returns422()
    {
        var (token, _) = await CreateSellerForCurrentUserAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var invalidSheba = ValidKyc();
        invalidSheba.Sheba = "IR120570028180010854800014";
        var response = await Client.PutAsJsonAsync("/api/v1/sellers/me/kyc", invalidSheba, TestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SubmitKyc_WithAnInvalidNationalId_Returns422()
    {
        var (token, _) = await CreateSellerForCurrentUserAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var invalidNationalId = ValidKyc();
        invalidNationalId.NationalId = "1234567890";
        var response = await Client.PutAsJsonAsync("/api/v1/sellers/me/kyc", invalidNationalId, TestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SubmitKyc_ForACompany_RequiresTheCompanyId()
    {
        var (token, _) = await CreateSellerForCurrentUserAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var companyWithoutId = ValidKyc();
        companyWithoutId.LegalType = SellerLegalType.Company;
        companyWithoutId.CompanyId = null;
        var response = await Client.PutAsJsonAsync("/api/v1/sellers/me/kyc", companyWithoutId, TestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task RejectKyc_WithoutAReason_Returns422_AndWithAReasonMarksTheSellerRejected()
    {
        var (token, sellerId) = await CreateSellerForCurrentUserAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        (await Client.PutAsJsonAsync("/api/v1/sellers/me/kyc", ValidKyc(), TestJson.Options)).StatusCode.Should().Be(HttpStatusCode.OK);

        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var withoutReason = await Client.PostAsJsonAsync($"/api/v1/sellers/{sellerId}/reject", new SellerKycDecisionDto(), TestJson.Options);
        withoutReason.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var reject = await Client.PostAsJsonAsync(
            $"/api/v1/sellers/{sellerId}/reject", new SellerKycDecisionDto { Reason = "تصویر مدارک ناخوانا بود" }, TestJson.Options);
        reject.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await reject.Content.ReadFromJsonAsync<SellerDto>(TestJson.Options);
        dto!.KycStatus.Should().Be(SellerKycStatus.Rejected);
        dto.Status.Should().Be(SellerStatus.Rejected);
    }

    [Fact]
    public async Task ApproveKyc_WithoutABankAccount_Returns409SellerBankAccountRequired()
    {
        // فروشندهٔ قدیمی: KYC در انتظار ولی بدون حساب بانکی.
        var (_, sellerId) = await CreateSellerForCurrentUserAsync();
        var db = GetService<AppDbContext>();
        var seller = await db.Seller.SingleAsync(s => s.SellerId == sellerId);
        seller.KycStatus = SellerKycStatus.Pending;
        await db.SaveChangesAsync();

        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var response = await Client.PostAsJsonAsync(
            $"/api/v1/sellers/{sellerId}/approve", new SellerKycDecisionDto(), TestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("SELLER_BANK_ACCOUNT_REQUIRED");
    }

    [Fact]
    public async Task Pay_WithoutAVerifiedBankAccount_Returns409_AndDoesNotPay()
    {
        var payoutId = await CreatePayoutAsync(withVerifiedBankAccount: false);
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await Client.PostAsJsonAsync(
            $"/api/v1/seller-payouts/{payoutId}/pay", new MarkPayoutPaidRequest { Reference = "BANK-NO-IBAN" }, TestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("SELLER_BANK_ACCOUNT_REQUIRED");
        var db = GetService<AppDbContext>();
        db.ChangeTracker.Clear();
        (await db.SellerPayout.AsNoTracking().SingleAsync(p => p.SellerPayoutId == payoutId)).Status
            .Should().Be(PayoutStatus.Pending);
    }

    [Fact]
    public async Task Pay_WithAVerifiedBankAccount_StoresTheDestinationSheba()
    {
        var payoutId = await CreatePayoutAsync(withVerifiedBankAccount: true);
        var adminToken = await GetAdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var response = await Client.PostAsJsonAsync(
            $"/api/v1/seller-payouts/{payoutId}/pay", new MarkPayoutPaidRequest { Reference = "BANK-OK" }, TestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = await response.Content.ReadFromJsonAsync<SellerPayoutDto>(TestJson.Options);
        dto!.DestinationSheba.Should().Be(ValidSheba);
        dto.Status.Should().Be(PayoutStatus.Paid);
    }

    [Fact]
    public async Task AnonymousSellerView_HidesUserIdKycAndBankData_AndHidesNonApprovedSellers()
    {
        var (_, sellerId) = await CreateSellerForCurrentUserAsync();
        var db = GetService<AppDbContext>();

        // پیش از تأیید: نمای عمومی 404 است.
        Client.DefaultRequestHeaders.Authorization = null;
        (await Client.GetAsync($"/api/v1/sellers/{sellerId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var seller = await db.Seller.SingleAsync(s => s.SellerId == sellerId);
        seller.Status = SellerStatus.Approved;
        seller.IsActive = true;
        seller.NationalId = "0499370899";
        seller.KycStatus = SellerKycStatus.Approved;
        db.SellerBankAccount.Add(new SellerBankAccount
        {
            SellerId = sellerId,
            Sheba = ValidSheba,
            HolderName = seller.StoreName,
            IsVerified = true
        });
        await db.SaveChangesAsync();

        var response = await Client.GetAsync($"/api/v1/sellers/{sellerId}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        json.Should().NotContain("userId");
        json.Should().NotContain("nationalId");
        json.Should().NotContain("sheba");
        json.Should().NotContain("kycStatus");
        json.Should().Contain("storeName");
    }

    [Fact]
    public async Task SellOldApprovedSeller_MigratedAsApprovedLegacy_CanStillSubmitKyc()
    {
        // دادهٔ پیش از Batch 50: ApprovedLegacy باید بتواند شبا ثبت کند (تا پیش از نخستین تسویه).
        var (token, sellerId) = await CreateSellerForCurrentUserAsync();
        var db = GetService<AppDbContext>();
        var seller = await db.Seller.SingleAsync(s => s.SellerId == sellerId);
        seller.Status = SellerStatus.Approved;
        seller.KycStatus = SellerKycStatus.ApprovedLegacy;
        await db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await Client.PutAsJsonAsync("/api/v1/sellers/me/kyc", ValidKyc(), TestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<SellerDto>(TestJson.Options))!.KycStatus.Should().Be(SellerKycStatus.Pending);
    }

    // ==================== helpers ====================

    private static SubmitSellerKycDto ValidKyc() => new()
    {
        LegalType = SellerLegalType.Person,
        NationalId = "0499370899",
        BusinessPhone = "09121234567",
        Sheba = ValidSheba,
        BankAccountHolderName = "Sasan Boddouhi"
    };

    private async Task<(string Token, int SellerId)> CreateSellerForCurrentUserAsync()
    {
        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var register = await Client.PostRegisterWithVerifiedPhoneAsync(Factory, new
        {
            PhoneNumber = phone,
            Password = "Customer@123",
            FirstName = "Kyc",
            LastName = "Seller",
            DeviceId = $"device-{Guid.NewGuid():N}",
            DateOfBirth = "1370/01/01"
        });
        register.EnsureSuccessStatusCode();
        var auth = await register.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        var created = await Client.PostAsJsonAsync("/api/v1/sellers", new CreateSellerDto
        {
            StoreName = ($"KycStore-{Guid.NewGuid():N}")[..30],
            Slug = ($"kyc-{Guid.NewGuid():N}")[..20]
        }, TestJson.Options);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var seller = await created.Content.ReadFromJsonAsync<SellerDto>(TestJson.Options);

        return (auth.AccessToken, seller!.SellerId);
    }

    private async Task<int> CreatePayoutAsync(bool withVerifiedBankAccount)
    {
        var db = GetService<AppDbContext>();
        var user = new User
        {
            FirstName = "Payout",
            LastName = "Seller",
            PhoneNumber = $"09{Random.Shared.Next(100000000, 999999999)}",
            PasswordHash = "hash",
            UserType = UserType.Customer,
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.User.Add(user);
        await db.SaveChangesAsync();

        var seller = new Seller
        {
            UserId = user.UserId,
            StoreName = $"PayoutKyc-{Guid.NewGuid():N}",
            Status = SellerStatus.Approved,
            IsActive = true
        };
        db.Seller.Add(seller);
        await db.SaveChangesAsync();

        if (withVerifiedBankAccount)
        {
            db.SellerBankAccount.Add(new SellerBankAccount
            {
                SellerId = seller.SellerId,
                Sheba = ValidSheba,
                HolderName = seller.StoreName,
                IsVerified = true
            });
        }

        var payout = new SellerPayout(
            seller.SellerId,
            null,
            250_000m,
            DateTime.UtcNow.AddDays(-14),
            DateTime.UtcNow.AddDays(-7));
        db.SellerPayout.Add(payout);
        await db.SaveChangesAsync();

        return payout.SellerPayoutId;
    }
}