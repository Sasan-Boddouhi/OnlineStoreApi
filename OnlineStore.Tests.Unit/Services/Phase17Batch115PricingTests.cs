using Application.Entities;
using BusinessLogic.DTOs.Pricing;
using BusinessLogic.Services.Implementations;
using FluentAssertions;

namespace OnlineStore.Tests.Unit.Services;

public sealed class Phase17Batch115PricingTests
{
    private readonly PricingService _service = new();

    [Fact]
    public void Calculate_TargetedCoupon_SplitsDiscountOnlyAcrossEligibleSellerGroup()
    {
        var request = new PricingRequest(
            Groups:
            [
                new PricingGroupInput(SellerId: 10, SubTotal: 200_000m, CommissionRate: 10m, EligibleSubTotal: 200_000m),
                new PricingGroupInput(SellerId: 20, SubTotal: 300_000m, CommissionRate: 10m, EligibleSubTotal: 0m)
            ],
            ShippingFeePerParcel: 20_000m,
            Coupon: new PricingCoupon(
                DiscountPercentage: 25m,
                MaxDiscountAmount: null,
                FundedBy: CouponFundingSource.Seller,
                DiscountType: CouponDiscountType.Percentage,
                FixedAmount: null,
                EligibleItemsTotal: 200_000m),
            MinimumPayableAmount: 10_000m);

        var result = _service.Calculate(request);

        result.DiscountAmount.Should().Be(50_000m);
        var seller10 = result.Groups.Single(g => g.SellerId == 10);
        var seller20 = result.Groups.Single(g => g.SellerId == 20);

        seller10.DiscountAmount.Should().Be(50_000m, "all targeted coupon discount belongs to the eligible seller");
        seller10.SellerFundedDiscount.Should().Be(50_000m);
        seller20.DiscountAmount.Should().Be(0m, "ineligible seller must not absorb targeted coupon discount");
        seller20.SellerFundedDiscount.Should().Be(0m);
    }
}