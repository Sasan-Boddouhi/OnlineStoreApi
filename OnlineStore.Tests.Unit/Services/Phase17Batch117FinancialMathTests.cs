using Application.Common.Helpers;
using Application.Entities;
using BusinessLogic.DTOs.Pricing;
using BusinessLogic.Services.Implementations;
using FluentAssertions;

namespace OnlineStore.Tests.Unit.Services;

public sealed class Phase17Batch117FinancialMathTests
{
    private readonly PricingService _service = new();

    [Theory]
    [InlineData(100_001, 33_333, 77_777, 10, 13, 17, 15, CouponFundingSource.Platform, CouponDiscountType.Percentage)]
    [InlineData(100_001, 33_333, 77_777, 10, 13, 17, 25, CouponFundingSource.Seller, CouponDiscountType.Percentage)]
    [InlineData(123_456, 654_321, 99_999, 7, 12, 5, 100_000, CouponFundingSource.Platform, CouponDiscountType.FixedAmount)]
    [InlineData(123_456, 654_321, 99_999, 7, 12, 5, 100_000, CouponFundingSource.Seller, CouponDiscountType.FixedAmount)]
    [InlineData(50_000, 50_000, 50_000, 10, 10, 10, 99, CouponFundingSource.Platform, CouponDiscountType.Percentage)]
    [InlineData(50_000, 50_000, 50_000, 10, 10, 10, 149_000, CouponFundingSource.Seller, CouponDiscountType.FixedAmount)]
    public void Calculate_OddAmountsThreeSellersAllModes_HoldsExactWholeRialInvariant(
        decimal sub1,
        decimal sub2,
        decimal sub3,
        decimal rate1,
        decimal rate2,
        decimal rate3,
        decimal couponValue,
        CouponFundingSource fundedBy,
        CouponDiscountType discountType)
    {
        var coupon = discountType == CouponDiscountType.Percentage
            ? new PricingCoupon(couponValue, MaxDiscountAmount: 120_000m, fundedBy, discountType)
            : new PricingCoupon(0m, MaxDiscountAmount: null, fundedBy, discountType, FixedAmount: couponValue);

        var request = new PricingRequest(
            Groups:
            [
                new PricingGroupInput(SellerId: 3, SubTotal: sub3, CommissionRate: rate3, ShippingFeeOverride: 47_500m),
                new PricingGroupInput(SellerId: 1, SubTotal: sub1, CommissionRate: rate1, ShippingFeeOverride: 21_000m),
                new PricingGroupInput(SellerId: 2, SubTotal: sub2, CommissionRate: rate2, ShippingFeeOverride: 0m)
            ],
            ShippingFeePerParcel: 999_999m,
            Coupon: coupon,
            MinimumPayableAmount: 10_000m);

        var result = _service.Calculate(request);

        RialMoney.IsWhole(result.ItemsTotal).Should().BeTrue();
        RialMoney.IsWhole(result.DiscountAmount).Should().BeTrue();
        RialMoney.IsWhole(result.ShippingTotal).Should().BeTrue();
        RialMoney.IsWhole(result.PayableTotal).Should().BeTrue();
        RialMoney.IsWhole(result.PlatformDiscountCost).Should().BeTrue();

        result.ItemsTotal.Should().Be(sub1 + sub2 + sub3);
        result.ShippingTotal.Should().Be(68_500m);
        result.PayableTotal.Should().BeGreaterOrEqualTo(10_000m);
        result.PayableTotal.Should().Be(result.ItemsTotal - result.DiscountAmount + result.ShippingTotal);
        result.Groups.Sum(g => g.DiscountAmount).Should().Be(result.DiscountAmount);
        result.Groups.Sum(g => g.ShippingAmount).Should().Be(result.ShippingTotal);

        foreach (var group in result.Groups)
        {
            RialMoney.IsWhole(group.DiscountAmount).Should().BeTrue();
            RialMoney.IsWhole(group.CommissionAmount).Should().BeTrue();
            RialMoney.IsWhole(group.SellerPayable).Should().BeTrue();
            group.DiscountAmount.Should().BeInRange(0m, group.SubTotal);
            group.SellerPayable.Should().BeGreaterOrEqualTo(0m);
            group.SellerPayable.Should().Be(group.SubTotal - group.SellerFundedDiscount - group.CommissionAmount + group.ShippingAmount);
        }

        var settled = result.Groups.Sum(g => g.SellerPayable)
                      + result.Groups.Sum(g => g.CommissionAmount)
                      - result.PlatformDiscountCost;
        settled.Should().Be(result.PayableTotal);
    }

    [Fact]
    public void Calculate_TargetedCouponLargerThanEligibleGroup_CapsToEligibleSubTotal_AndNeverDiscountsOtherSeller()
    {
        var request = new PricingRequest(
            Groups:
            [
                new PricingGroupInput(SellerId: 10, SubTotal: 80_000m, CommissionRate: 10m, EligibleSubTotal: 80_000m, ShippingFeeOverride: 25_000m),
                new PricingGroupInput(SellerId: 20, SubTotal: 400_000m, CommissionRate: 10m, EligibleSubTotal: 0m, ShippingFeeOverride: 35_000m)
            ],
            ShippingFeePerParcel: 0m,
            Coupon: new PricingCoupon(
                DiscountPercentage: 0m,
                MaxDiscountAmount: null,
                FundedBy: CouponFundingSource.Platform,
                DiscountType: CouponDiscountType.FixedAmount,
                FixedAmount: 150_000m,
                EligibleItemsTotal: 80_000m),
            MinimumPayableAmount: 10_000m);

        var result = _service.Calculate(request);

        result.DiscountAmount.Should().Be(80_000m);
        result.Groups.Single(g => g.SellerId == 10).DiscountAmount.Should().Be(80_000m);
        result.Groups.Single(g => g.SellerId == 20).DiscountAmount.Should().Be(0m);
        result.ShippingTotal.Should().Be(60_000m);
        result.PayableTotal.Should().Be(460_000m);

        var settled = result.Groups.Sum(g => g.SellerPayable)
                      + result.Groups.Sum(g => g.CommissionAmount)
                      - result.PlatformDiscountCost;
        settled.Should().Be(result.PayableTotal);
    }

    [Fact]
    public void Calculate_CouponWouldDropPayableBelowGatewayMinimum_CapsDiscountAndFlagsIt()
    {
        var request = new PricingRequest(
            Groups:
            [
                new PricingGroupInput(SellerId: 1, SubTotal: 50_000m, CommissionRate: 10m, ShippingFeeOverride: 0m)
            ],
            ShippingFeePerParcel: 0m,
            Coupon: new PricingCoupon(
                DiscountPercentage: 100m,
                MaxDiscountAmount: null,
                FundedBy: CouponFundingSource.Platform),
            MinimumPayableAmount: 10_000m);

        var result = _service.Calculate(request);

        result.DiscountCappedByMinimumPayable.Should().BeTrue();
        result.DiscountAmount.Should().Be(40_000m);
        result.PayableTotal.Should().Be(10_000m);
    }
}