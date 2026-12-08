using BusinessLogic.DTOs.Auth;
using BusinessLogic.Validators.Auth;
using BusinessLogic.DTOs.Product;
using BusinessLogic.Validators.Products;
using FluentValidation.TestHelper;
using Xunit;

namespace OnlineStore.Tests.Unit.Validators;

public class RegisterDtoValidatorTests
{
    private readonly RegisterDtoValidator _validator = new();

    [Fact]
    public void ValidRegisterDto_PassesValidation()
    {
        var dto = new RegisterDto
        {
            FirstName = "John",
            LastName = "Doe",
            PhoneNumber = "09123456789",
            Password = "Passw0rd",
            DateOfBirth = "1370/01/01"
        };
        var result = _validator.TestValidate(dto);
        result.ShouldNotHaveAnyValidationErrors();
    }

    /// <summary>Batch 47 (SEC-03): رمز دست‌کم ۸ نویسه با حداقل یک حرف و یک رقم (حروف و ارقام فارسی هم پذیرفته‌اند).</summary>
    [Theory]
    [InlineData("123456")]      // the old minimum (6) is no longer enough
    [InlineData("abc1234")]     // 7 characters
    [InlineData("abcdefgh")]    // no digit
    [InlineData("12345678")]    // no letter
    [InlineData("")]
    public void Batch47_PasswordBreakingThePolicy_FailsValidation(string password)
    {
        var dto = new RegisterDto { FirstName = "John", LastName = "Doe", PhoneNumber = "09123456789", Password = password };
        _validator.TestValidate(dto).ShouldHaveValidationErrorFor(x => x.Password);
    }

    [Theory]
    [InlineData("Passw0rd")]
    [InlineData("رمزعبور۱۲۳")]
    [InlineData("abcdefg1")]
    public void Batch47_PasswordMeetingThePolicy_Passes(string password)
    {
        var dto = new RegisterDto { FirstName = "John", LastName = "Doe", PhoneNumber = "09123456789", Password = password };
        _validator.TestValidate(dto).ShouldNotHaveValidationErrorFor(x => x.Password);
    }

    [Fact]
    public void ValidRegisterDto_WithoutDateOfBirth_PassesValidation()
    {
        var dto = new RegisterDto
        {
            FirstName = "John",
            LastName = "Doe",
            PhoneNumber = "09123456789",
            Password = "Passw0rd",
            DateOfBirth = null
        };
        var result = _validator.TestValidate(dto);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void InvalidDateOfBirth_FailsValidation()
    {
        var dto = new RegisterDto
        {
            FirstName = "John",
            LastName = "Doe",
            PhoneNumber = "09123456789",
            Password = "Passw0rd",
            DateOfBirth = "invalid-date"
        };
        var result = _validator.TestValidate(dto);
        result.ShouldHaveValidationErrorFor(x => x.DateOfBirth);
    }

    [Fact]
    public void InvalidPhoneNumber_FailsValidation()
    {
        var dto = new RegisterDto { PhoneNumber = "12345" };
        var result = _validator.TestValidate(dto);
        result.ShouldHaveValidationErrorFor(x => x.PhoneNumber);
    }
}

public class CreateProductDtoValidatorTests
{
    private readonly CreateProductDtoValidator _validator = new();

    [Fact]
    public void ValidProduct_Passes()
    {
        var dto = new CreateProductDto { Name = "Laptop", Price = 1000, SubcategoryId = 1 };
        var result = _validator.TestValidate(dto);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void PriceZero_Fails()
    {
        var dto = new CreateProductDto { Name = "Laptop", Price = 0, SubcategoryId = 1 };
        var result = _validator.TestValidate(dto);
        result.ShouldHaveValidationErrorFor(x => x.Price);
    }
}