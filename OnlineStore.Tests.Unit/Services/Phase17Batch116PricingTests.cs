using Application.Entities;
using Application.Exceptions;
using BusinessLogic.DTOs.Pricing;
using BusinessLogic.Services.Implementations;
using FluentAssertions;

namespace OnlineStore.Tests.Unit.Services;

public sealed class Phase17Batch116PricingTests
{
    private readonly PricingService _service = new();

    [Fact]
    public void Calculate_PerSellerShippingFeeOverride_SumsIndividualParcelCosts_AndMaintainsInvariant()
    {
        var request = new PricingRequest(
            Groups:
            [
                new PricingGroupInput(SellerId: 1, SubTotal: 200_000m, CommissionRate: 10m, ShippingFeeOverride: 30_000m),
                new PricingGroupInput(SellerId: 2, SubTotal: 500_000m, CommissionRate: 15m, ShippingFeeOverride: 70_000m)
            ],
            ShippingFeePerParcel: 99_000m,
            Coupon: new PricingCoupon(
                DiscountPercentage: 10m,
                MaxDiscountAmount: null,
                FundedBy: CouponFundingSource.Platform),
            MinimumPayableAmount: 10_000m);

        var result = _service.Calculate(request);

        result.ShippingTotal.Should().Be(100_000m);
        result.Groups.Single(g => g.SellerId == 1).ShippingAmount.Should().Be(30_000m);
        result.Groups.Single(g => g.SellerId == 2).ShippingAmount.Should().Be(70_000m);
        result.PayableTotal.Should().Be(700_000m - 70_000m + 100_000m);

        var settled = result.Groups.Sum(g => g.SellerPayable)
                      + result.Groups.Sum(g => g.CommissionAmount)
                      - result.PlatformDiscountCost;
        settled.Should().Be(result.PayableTotal);
    }

    [Fact]
    public void Calculate_NegativeShippingFeeOverride_ThrowsArgumentOutOfRange()
    {
        var request = new PricingRequest(
            Groups:
            [
                new PricingGroupInput(SellerId: 1, SubTotal: 100_000m, CommissionRate: 10m, ShippingFeeOverride: -1000m)
            ],
            ShippingFeePerParcel: 0m,
            Coupon: null,
            MinimumPayableAmount: 0m);

        Action act = () => _service.Calculate(request);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Calculate_FractionalShippingFeeOverride_ThrowsBusinessRuleViolation()
    {
        var request = new PricingRequest(
            Groups:
            [
                new PricingGroupInput(SellerId: 1, SubTotal: 100_000m, CommissionRate: 10m, ShippingFeeOverride: 1000.5m)
            ],
            ShippingFeePerParcel: 0m,
            Coupon: null,
            MinimumPayableAmount: 0m);

        Action act = () => _service.Calculate(request);
        act.Should().Throw<BusinessRuleViolationException>();
    }
}