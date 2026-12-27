using Application.Common.Helpers;
using Application.Exceptions;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    [Table("Order")]
    public class Order : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int OrderId { get; set; }

        public DateTime OrderDate { get; set; }

        /// <summary>
        /// Batch 62 (PM-01): شمارهٔ خوانای یکتا برای مشتری و پشتیبانی. پس از درج از شناسه ساخته می‌شود
        /// (<c>OS00000001</c>)؛ مقدار موقت تا آن لحظه یکتاست.
        /// </summary>
        [Required, MaxLength(20)]
        public string OrderNumber { get; set; } = "T" + Guid.NewGuid().ToString("N")[..12];

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalAmount { get; private set; }

        public OrderStatus Status { get; private set; } = OrderStatus.Pending;

        [Column(TypeName = "decimal(18,2)")]
        public decimal ShippingCost { get; set; } = 0;

        [Column(TypeName = "decimal(18,2)")]
        public decimal DiscountAmount { get; set; } = 0;

        public int? ShippingMethodId { get; set; }

        [ForeignKey(nameof(ShippingMethodId))]
        public virtual ShippingMethod? ShippingMethod { get; set; }

        public int? CouponId { get; set; }

        [ForeignKey(nameof(CouponId))]
        public virtual Coupon? Coupon { get; set; }

        // Shipping Snapshot
        [Required, MaxLength(200)]
        public string ShippingFullName { get; set; } = null!;

        [Required, MaxLength(500)]
        public string ShippingAddress { get; set; } = null!;

        [Required, MaxLength(20)]
        public string ShippingPhoneNumber { get; set; } = null!;

        // Batch 62 (PM-01): snapshot آدرس، تا تغییر آدرس مشتری سفارش‌های قدیمی را عوض نکند.
        [MaxLength(100)]
        public string? ShippingProvince { get; set; }

        [MaxLength(100)]
        public string? ShippingCity { get; set; }

        [MaxLength(20)]
        public string? ShippingPostalCode { get; set; }

        /// <summary>Batch 62: یادداشت اختیاری مشتری هنگام ثبت سفارش.</summary>
        [MaxLength(1000)]
        public string? CustomerNote { get; set; }

        /// <summary>Batch 62: لحظهٔ اولین پرداخت موفق (UTC).</summary>
        public DateTime? PaidAtUtc { get; private set; }

        /// <summary>Batch 62: لحظهٔ لغو سفارش (UTC).</summary>
        public DateTime? CancelledAtUtc { get; private set; }

        public int CustomerId { get; set; }
        public virtual Customer Customer { get; set; } = null!;

        public virtual ICollection<OrderItem> OrderItems { get; set; } = new HashSet<OrderItem>();

        /// <summary>Phase 3: یک گروه به‌ازای هر فروشندهٔ حاضر در سفارش.</summary>
        public virtual ICollection<OrderSellerGroup> SellerGroups { get; set; } = new HashSet<OrderSellerGroup>();
        public virtual Invoice? Invoice { get; set; }
        public virtual ICollection<Payment> Payments { get; set; } = new HashSet<Payment>();

        [MaxLength(100)]
        public string? IdempotencyKey { get; set; }

        public bool CouponQuotaRefunded { get; set; } = false;

        /// <summary>Phase 17 (Batch 105): مبلغی از سفارش که از اعتبار کیف پول مشتری کسر شده است (ریال کامل).</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal WalletAmountUsed { get; private set; } = 0m;

        /// <summary>Phase 17 (Batch 105): پرچم جلوگیری از بازگشت دوبارهٔ اعتبار کیف پول هنگام لغو/مرجوعی.</summary>
        public bool WalletRefunded { get; set; } = false;

        /// <summary>Phase 17 (Batch 108): روش پرداخت سفارش (درگاه آنلاین، کیف پول، پرداخت در محل یا کارت‌به‌کارت).</summary>
        public OrderPaymentMethod PaymentMethod { get; set; } = OrderPaymentMethod.OnlineGateway;

        /// <summary>Phase 17 (Batch 108): شماره پیگیری/ارجاع فیش واریز کارت‌به‌کارت ارسال‌شده توسط مشتری.</summary>
        [MaxLength(120)]
        public string? BankTransferReceiptReference { get; set; }

        /// <summary>Phase 17 (Batch 108): نشانی تصویر فیش واریز کارت‌به‌کارت (اختیاری).</summary>
        [MaxLength(500)]
        public string? BankTransferReceiptUrl { get; set; }

        /// <summary>Phase 17 (Batch 108): زمان ارسال فیش کارت‌به‌کارت (UTC).</summary>
        public DateTime? BankTransferSubmittedAtUtc { get; set; }

        /// <summary>مبلغ باقی‌ماندهٔ قابل پرداخت از طریق درگاه بانکی.</summary>
        [NotMapped]
        public decimal GatewayPayableAmount => Math.Max(0m, TotalAmount - WalletAmountUsed);

        /// <summary>Phase 17 (Batch 105): خط زمانی تغییرات وضعیت سفارش.</summary>
        public virtual ICollection<OrderStatusHistory> StatusHistory { get; set; } = new HashSet<OrderStatusHistory>();

        [Timestamp]
        public byte[] RowVersion { get; set; } = new byte[8];

        public void AddItem(OrderItem item)
        {
            item.OrderId = OrderId;
            OrderItems.Add(item);
            RecalculateTotal();
        }

        public void RemoveItem(OrderItem item)
        {
            OrderItems.Remove(item);
            RecalculateTotal();
        }

        public void Confirm()
        {
            if (Status != OrderStatus.Pending)
                throw new BusinessRuleViolationException("Only pending orders can be confirmed.", "ORDER_INVALID_STATE");
            Status = OrderStatus.Processing;
        }

        public void MarkShipped()
        {
            if (Status != OrderStatus.Processing)
                throw new BusinessRuleViolationException("Only processing orders can be marked as shipped.", "ORDER_INVALID_STATE");

            Status = OrderStatus.Shipped;
        }

        /// <summary>Phase 3: تحویل سفارش — پیش‌نیاز ساخت SellerPayout.</summary>
        public void MarkDelivered()
        {
            if (Status != OrderStatus.Processing && Status != OrderStatus.Shipped)
                throw new BusinessRuleViolationException("Only processing or shipped orders can be delivered.", "ORDER_INVALID_STATE");

            Status = OrderStatus.Delivered;
        }

        public void Cancel(DateTime cancelledAtUtc)
        {
            if (Status == OrderStatus.Shipped || Status == OrderStatus.Delivered || Status == OrderStatus.Returned)
                throw new BusinessRuleViolationException("Cannot cancel shipped, delivered, or returned orders.", "ORDER_INVALID_STATE");
            Status = OrderStatus.Cancelled;
            CancelledAtUtc ??= cancelledAtUtc;
        }

        /// <summary>Batch 62: زمان اولین پرداخت موفق را ثبت می‌کند؛ فراخوانی تکراری مقدار اول را نگه می‌دارد.</summary>
        public void MarkPaid(DateTime paidAtUtc) => PaidAtUtc ??= paidAtUtc;

        /// <summary>
        /// Phase 9 (R43): برگشت سفارش تحویل‌شده.
        ///
        /// از <see cref="Cancel"/> جدا است چون «لغو» و «مرجوعی» دو رویداد تجاری
        /// متفاوت‌اند: لغو پیش از تحویل، مرجوعی پس از آن. یکی‌کردنشان باعث می‌شد
        /// گزارش «سفارش‌های لغوشده» و «نرخ مرجوعی» قابل تفکیک نباشد.
        /// </summary>
        public void MarkReturned()
        {
            if (Status != OrderStatus.Delivered)
                throw new BusinessRuleViolationException("Only delivered orders can be returned.", "ORDER_INVALID_STATE");

            Status = OrderStatus.Returned;
        }

        /// <summary>
        /// تخفیف و هزینهٔ ارسال محاسبه‌شده توسط <c>IPricingService</c> را روی سفارش ثبت می‌کند.
        /// Batch 45 (FIN-06/FIN-09): هر دو مبلغ ریال کامل و نامنفی‌اند و تخفیف هرگز از جمع اقلام بیشتر نیست؛
        /// در غیر این صورت قیمت‌گذاری خطا دارد و سفارش ثبت نمی‌شود (پیش‌تر کسر ریال بی‌صدا ذخیره می‌شد).
        /// <paramref name="shippingCost"/> جمع هزینهٔ ارسال همهٔ بسته‌هاست (یک هزینه به‌ازای هر فروشنده، تصمیم N4).
        /// </summary>
        public void ApplyDiscountsAndShipping(decimal discount, decimal shippingCost, int? couponId, int? shippingMethodId)
        {
            var itemsTotal = ItemsTotal();
            if (discount < 0 || shippingCost < 0 || discount > itemsTotal
                || !RialMoney.IsWhole(discount) || !RialMoney.IsWhole(shippingCost))
                throw new BusinessRuleViolationException("Order discount or shipping is out of range or not whole rials.", "PRICING_INVARIANT_VIOLATED");

            DiscountAmount = discount;
            ShippingCost = shippingCost;
            CouponId = couponId;
            ShippingMethodId = shippingMethodId;
            RecalculateTotal();
        }

        /// <summary>Phase 17 (Batch 105): ثبت مبلغ کسرشده از کیف پول روی سفارش (حداکثر برابر TotalAmount و ریال کامل).</summary>
        public void ApplyWalletPayment(decimal walletAmountRial)
        {
            if (walletAmountRial < 0m || walletAmountRial > TotalAmount || !RialMoney.IsWhole(walletAmountRial))
                throw new BusinessRuleViolationException("Wallet payment amount is out of range or not whole rials.", "INVALID_WALLET_AMOUNT");

            WalletAmountUsed = walletAmountRial;
        }

        private void RecalculateTotal()
        {
            TotalAmount = Math.Max(0, ItemsTotal() - DiscountAmount + ShippingCost);
        }

        /// <summary>Batch 45b: جمع اقلام با همان گرد کردن هر قلم که جمع گروه فروشنده دارد (<see cref="RialMoney.LineTotal"/>).</summary>
        private decimal ItemsTotal() => OrderItems.Sum(i => RialMoney.LineTotal(i.Quantity, i.UnitPrice));
    }

    public enum OrderStatus
    {
        Pending = 0,
        Processing = 1,
        Shipped = 2,
        Delivered = 3,
        Cancelled = 4,
        Returned = 5
    }

    /// <summary>Phase 17 (Batch 108): روش پرداخت انتخاب‌شده برای سفارش.</summary>
    public enum OrderPaymentMethod
    {
        OnlineGateway = 0,
        Wallet = 1,
        CashOnDelivery = 2,
        BankTransfer = 3
    }
}