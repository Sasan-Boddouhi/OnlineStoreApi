using Application.Common.Helpers;
using Application.Entities;
using Application.Exceptions;
using BusinessLogic.DTOs.Pricing;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 45 — مدل پول یک سفارش (تصمیم‌های N4 تا N7). خالص و بدون دیتابیس.
/// <list type="bullet">
/// <item>همهٔ مبالغ ریال کامل‌اند؛ تخفیف و کمیسیون با «نیمه به دور از صفر» گرد می‌شوند (<see cref="RialMoney"/>).</item>
/// <item>ارسال: هر گروه فروشنده یک بسته است و هزینهٔ پایهٔ روش ارسال را جدا می‌گیرد؛ مشتری جمع را می‌پردازد و
/// هزینهٔ هر بسته به ارسال‌کنندهٔ همان بسته (فروشنده) بستانکار می‌شود — داخل سهم فروشنده است و هرگز کسر نمی‌شود
/// (N4، FIN-04، FIN-10).</item>
/// <item>تخفیف: درصد روی جمع اقلام، سپس سقف کوپن، سپس سقفی که مبلغ قابل پرداخت را در حداقل درگاه نگه می‌دارد (N7، FIN-09).
/// سهم هر گروه به نسبت جمع اقلامش؛ باقیماندهٔ گرد کردن روی بزرگ‌ترین گروه (Batch 45b؛ در تساوی، بزرگ‌ترین شناسهٔ فروشنده).</item>
/// <item>کمیسیون: کوپن پلتفرم ⇒ روی جمع اقلام پیش از تخفیف و تخفیف هزینهٔ پلتفرم است؛ کوپن فروشنده ⇒ روی مبلغ پس از
/// تخفیف و تخفیف از سهم فروشنده کم می‌شود (N5، FIN-14).</item>
/// </list>
/// ناوردا (ارسال داخل سهم فروشنده است): Σ سهم فروشنده + Σ کمیسیون − هزینهٔ کوپن پلتفرم = مبلغ قابل پرداخت.
/// </summary>
public sealed class PricingService : IPricingService
{
    public PricingResult Calculate(PricingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Groups is null || request.Groups.Count == 0)
            throw new ArgumentException("A priced order needs at least one seller group.", nameof(request));

        // ترتیب قطعی (شناسهٔ فروشنده) تا در تساوی جمع اقلام، باقیماندهٔ تقسیم همیشه روی یک گروه مشخص بنشیند.
        var groups = request.Groups.OrderBy(g => g.SellerId).ToList();

        foreach (var group in groups)
        {
            if (group.SubTotal < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "A group sub-total cannot be negative.");
            if (group.CommissionRate < 0 || group.CommissionRate > 100)
                throw new ArgumentOutOfRangeException(nameof(request), "Commission rate must be between 0 and 100.");
            EnsureWhole(group.SubTotal);
            if (group.ShippingFeeOverride.HasValue)
            {
                if (group.ShippingFeeOverride.Value < 0)
                    throw new ArgumentOutOfRangeException(nameof(request), "A group shipping fee cannot be negative.");
                EnsureWhole(group.ShippingFeeOverride.Value);
            }
        }

        if (request.ShippingFeePerParcel < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Shipping fee cannot be negative.");
        EnsureWhole(request.ShippingFeePerParcel);

        var itemsTotal = groups.Sum(g => g.SubTotal);
        var shippingTotal = groups.Sum(g => g.ShippingFeeOverride ?? request.ShippingFeePerParcel);

        var (discount, cappedByMinimum) = CalculateDiscount(request, itemsTotal, shippingTotal);
        var shares = SplitDiscount(discount, groups);
        var platformFunded = request.Coupon?.FundedBy != CouponFundingSource.Seller;

        var priced = new List<SellerGroupPricing>(groups.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            var groupShipping = group.ShippingFeeOverride ?? request.ShippingFeePerParcel;
            var platformShare = platformFunded ? shares[i] : 0m;
            var sellerFunded = shares[i] - platformShare;
            var commission = RialMoney.Commission(group.SubTotal - sellerFunded, group.CommissionRate);
            var payable = RialMoney.SellerPayable(group.SubTotal, sellerFunded, commission, groupShipping);

            priced.Add(new SellerGroupPricing(
                group.SellerId,
                group.SubTotal,
                group.CommissionRate,
                shares[i],
                platformShare,
                sellerFunded,
                groupShipping,
                commission,
                payable));
        }

        var payableTotal = itemsTotal - discount + shippingTotal;
        var platformCost = priced.Sum(g => g.PlatformDiscountShare);

        // ناوردای پول: اگر روزی یک تغییر آن را بشکند، سفارش ثبت نمی‌شود (بهتر از ثبت پول ناجور).
        var settled = priced.Sum(g => g.SellerPayable) + priced.Sum(g => g.CommissionAmount) - platformCost;
        if (settled != payableTotal || priced.Sum(g => g.DiscountAmount) != discount
            || priced.Any(g => g.SellerPayable < 0 || g.DiscountAmount > g.SubTotal))
            throw new InvalidOperationException(
                $"Pricing invariant violated: settled {settled} != payable {payableTotal}.");

        return new PricingResult(
            itemsTotal,
            discount,
            cappedByMinimum,
            shippingTotal,
            payableTotal,
            platformCost,
            priced);
    }

    /// <summary>
    /// تخفیف کوپن: درصد روی جمع اقلام (گرد به ریال کامل) یا مبلغ ثابت (Batch 72)، سقف کوپن (کف ریال)،
    /// حداکثر برابر جمع اقلام، و در پایان سقف N7: مبلغ قابل پرداخت هرگز زیر حداقل درگاه نمی‌رود.
    /// </summary>
    private static (decimal Discount, bool CappedByMinimum) CalculateDiscount(
        PricingRequest request, decimal itemsTotal, decimal shippingTotal)
    {
        var coupon = request.Coupon;
        if (coupon is null || itemsTotal <= 0)
            return (0m, false);

        var discountBase = coupon.EligibleItemsTotal.HasValue
            ? Math.Min(itemsTotal, Math.Max(0m, coupon.EligibleItemsTotal.Value))
            : itemsTotal;
        if (discountBase <= 0)
            return (0m, false);

        decimal discount;
        if (coupon.DiscountType == CouponDiscountType.FixedAmount)
        {
            var fixedAmount = coupon.FixedAmount ?? 0m;
            if (fixedAmount <= 0)
                return (0m, false);

            // مبلغ ثابت هم مثل درصد به ریال کامل گرد می‌شود؛ سقف‌ها در ادامه اعمال می‌شوند.
            discount = RialMoney.Round(fixedAmount);
        }
        else
        {
            if (coupon.DiscountPercentage <= 0)
                return (0m, false);

            var percentage = Math.Min(coupon.DiscountPercentage, 100m);
            discount = RialMoney.Round(discountBase * percentage / 100m);
        }

        if (coupon.MaxDiscountAmount.HasValue)
            discount = Math.Min(discount, Math.Max(0m, decimal.Floor(coupon.MaxDiscountAmount.Value)));

        discount = Math.Min(discount, discountBase);

        // حداقل درگاه به بالا گرد می‌شود تا مبلغ پرداختی هرگز زیر آن نباشد.
        var minimum = Math.Max(0m, decimal.Ceiling(request.MinimumPayableAmount));
        var allowed = Math.Max(0m, itemsTotal + shippingTotal - minimum);
        if (discount > allowed)
            return (allowed, true);

        return (discount, false);
    }

    /// <summary>
    /// تقسیم تخفیف بین گروه‌ها به نسبت جمع اقلام، هر سهم گرد به ریال کامل (نیمه به دور از صفر) و باقیمانده روی
    /// <b>بزرگ‌ترین</b> گروه (بیشترین جمع اقلام؛ در تساوی، بزرگ‌ترین شناسهٔ فروشنده) — Batch 45b به درخواست مالک:
    /// اختلاف گرد کردن روی گروهی می‌نشیند که نسبت به جمعش کمترین اثر را دارد.
    /// هیچ سهمی از جمع اقلام گروه خودش بیشتر نمی‌شود؛ اگر باقیماندهٔ بزرگ‌ترین گروه از جمع اقلامش بیشتر شود
    /// (فقط در تخفیف نزدیک ۱۰۰٪ ممکن است)، اضافه به گروه‌های دیگری که جا دارند برمی‌گردد.
    /// </summary>
    private static decimal[] SplitDiscount(decimal discount, IReadOnlyList<PricingGroupInput> groups)
    {
        var shares = new decimal[groups.Count];
        if (discount <= 0)
            return shares;

        var hasTargetedWeights = groups.Any(g => g.EligibleSubTotal.HasValue);
        var weights = hasTargetedWeights
            ? groups.Select(g => Math.Min(g.SubTotal, Math.Max(0m, g.EligibleSubTotal ?? 0m))).ToArray()
            : groups.Select(g => g.SubTotal).ToArray();
        var weightsTotal = weights.Sum();
        if (weightsTotal <= 0m)
        {
            weights = groups.Select(g => g.SubTotal).ToArray();
            weightsTotal = weights.Sum();
        }

        // گروه‌ها به ترتیب شناسهٔ فروشنده‌اند؛ «>=» در تساوی آخرین (بزرگ‌ترین شناسه) را برمی‌دارد.
        var largest = 0;
        for (var i = 1; i < groups.Count; i++)
        {
            if (weights[i] >= weights[largest])
                largest = i;
        }

        var allocated = 0m;
        for (var i = 0; i < groups.Count; i++)
        {
            if (i == largest || weights[i] <= 0m)
                continue;

            var share = RialMoney.Round(discount * weights[i] / weightsTotal);
            share = Math.Min(share, Math.Min(weights[i], discount - allocated));
            shares[i] = share;
            allocated += share;
        }

        var remainder = discount - allocated;
        var cap = weights[largest];
        var overflow = remainder - cap;
        if (overflow > 0)
        {
            remainder = cap;
            for (var j = groups.Count - 1; j >= 0 && overflow > 0; j--)
            {
                if (j == largest)
                    continue;

                var take = Math.Min(weights[j] - shares[j], overflow);
                if (take > 0)
                {
                    shares[j] += take;
                    overflow -= take;
                }
            }

            // اگر حداقل درگاه باعث شد تخفیف از مجموع وزن‌های هدفمند بیشتر شود، سرریز روی گروه‌های دارای ظرفیت می‌نشیند.
            if (overflow > 0)
            {
                for (var j = groups.Count - 1; j >= 0 && overflow > 0; j--)
                {
                    var take = Math.Min(groups[j].SubTotal - (j == largest ? remainder : shares[j]), overflow);
                    if (take > 0)
                    {
                        if (j == largest)
                            remainder += take;
                        else
                            shares[j] += take;
                        overflow -= take;
                    }
                }
            }
        }

        shares[largest] = remainder;
        return shares;
    }

    private static void EnsureWhole(decimal amount)
    {
        if (!RialMoney.IsWhole(amount))
            throw new BusinessRuleViolationException(
                "مبالغ سفارش باید ریال کامل باشند؛ قیمت یا هزینهٔ ارسال کسر ریال دارد.", RialMoney.NotWholeErrorCode);
    }
}