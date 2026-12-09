using Application.Options;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.Validators.Payment;
using FluentAssertions;
using Xunit;

namespace OnlineStore.Tests.Unit.Validators;

/// <summary>Batch 56 (N17): فقط نوع کلاینت web/android/ios برای آدرس بازگشت پذیرفته می‌شود.</summary>
public class Phase15Batch56PaymentReturnTargetValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("web")]
    [InlineData("android")]
    [InlineData("iOS")]
    public void KnownReturnTargets_AreAccepted(string? target)
    {
        var dto = new InitiatePaymentRequest { OrderId = 1, ReturnTarget = target };
        new InitiatePaymentRequestValidator().Validate(dto).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("desktop")]
    [InlineData("https://evil.example.com")]
    [InlineData("android;ios")]
    public void UnknownReturnTargets_AreRejected(string target)
    {
        var dto = new InitiatePaymentRequest { OrderId = 1, ReturnTarget = target };
        new InitiatePaymentRequestValidator().Validate(dto).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Production_RejectsAnHttpReturnTarget()
    {
        var settings = new PaymentGatewaySettings
        {
            Provider = "Zarinpal",
            MerchantId = "merchant",
            WebhookSecret = "secret",
            EnableRealGateway = true,
            CallbackUrl = "https://shop.example.com/payment/callback",
            ReturnTargets = new Dictionary<string, string> { ["android"] = "http://app.example.com/callback" }
        };

        ProductionConfigurationRules.ValidatePaymentGateway(settings, "Production")
            .Should().Contain(e => e.Contains("ReturnTargets:android"));
    }
}