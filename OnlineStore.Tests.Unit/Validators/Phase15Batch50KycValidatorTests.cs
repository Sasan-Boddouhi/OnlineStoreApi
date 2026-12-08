using Application.Entities;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.Validators.Seller;
using FluentAssertions;
using Xunit;

namespace OnlineStore.Tests.Unit.Validators;

/// <summary>Batch 50 (CEO-03): کد ملی، شناسهٔ شرکت، شبا و مدارک KYC — یک مورد پذیرفته و یک مورد رد برای هر قاعده.</summary>
public class Phase15Batch50KycValidatorTests
{
    private const string ValidSheba = "IR820540102680020817909002";

    private static SubmitSellerKycDto ValidKyc() => new()
    {
        LegalType = SellerLegalType.Person,
        NationalId = "0499370899",
        BusinessPhone = "09121234567",
        Sheba = ValidSheba,
        BankAccountHolderName = "Sasan Boddouhi"
    };

    [Fact]
    public void ValidPersonKyc_IsAccepted()
        => new SubmitSellerKycDtoValidator().Validate(ValidKyc()).IsValid.Should().BeTrue();

    [Fact]
    public void ValidCompanyKyc_IsAccepted()
    {
        var dto = ValidKyc();
        dto.LegalType = SellerLegalType.Company;
        dto.NationalId = null;
        dto.CompanyId = "10101234567";

        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("0499370898")] // رقم کنترل نادرست
    [InlineData("12345")]      // طول نادرست
    [InlineData("1111111111")] // ارقام تکراری
    public void InvalidNationalId_IsRejected(string nationalId)
    {
        var dto = ValidKyc();
        dto.NationalId = nationalId;

        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeFalse();
    }

    [Fact]
    public void PersonWithoutNationalId_IsRejected()
    {
        var dto = ValidKyc();
        dto.NationalId = null;

        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeFalse();
    }

    [Fact]
    public void CompanyWithoutCompanyId_IsRejected()
    {
        var dto = ValidKyc();
        dto.LegalType = SellerLegalType.Company;
        dto.NationalId = null;

        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("IR120570028180010854800014")] // mod-97 نادرست
    [InlineData("IR82054010268002081790900")]  // ۲۵ کاراکتر
    [InlineData("DE820540102680020817909002")] // پیشوند غیرایرانی
    public void InvalidSheba_IsRejected(string sheba)
    {
        var dto = ValidKyc();
        dto.Sheba = sheba;

        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Sheba_IsNormalisedToUpperCase_AndAcceptLowercaseInput()
    {
        var dto = ValidKyc();
        dto.Sheba = ValidSheba.ToLowerInvariant();

        IranianSheba.TryNormalize(dto.Sheba, out var canonical).Should().BeTrue();
        canonical.Should().Be(ValidSheba);
        IranianSheba.IsValid(dto.Sheba).Should().BeTrue();
        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("+98 912 123 4567")]
    [InlineData("00989121234567")]
    [InlineData("0912-123-4567")]
    public void ValidIranianPhones_AreAccepted(string phone)
    {
        var dto = ValidKyc();
        dto.BusinessPhone = phone;

        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("0212345678")] // تلفن ثابت
    [InlineData("0912123456")]  // یک رقم کم
    public void InvalidBusinessPhone_IsRejected(string phone)
    {
        var dto = ValidKyc();
        dto.BusinessPhone = phone;

        new SubmitSellerKycDtoValidator().Validate(dto).IsValid.Should().BeFalse();
    }

    [Fact]
    public void DecisionReasonLongerThan500_IsRejected()
    {
        var dto = new SellerKycDecisionDto { Reason = new string('x', 501) };
        new SellerKycDecisionDtoValidator().Validate(dto).IsValid.Should().BeFalse();
    }
}