using Application.Entities;

namespace BusinessLogic.DTOs.ProxyOrder;

public sealed class ProxyOrderWeightPresetDto
{
    public string Label { get; set; } = string.Empty;
    public int Grams { get; set; }
}

public sealed class ProxyOrderPublicConfigDto
{
    public bool Enabled { get; set; }
    public List<string> AllowedCurrencies { get; set; } = new();
    public decimal DefaultServiceFeePercent { get; set; }
    public decimal MinServiceFeeRial { get; set; }
    public decimal EstimatedShippingBaseRial { get; set; }
    public decimal InternationalShippingPerKgRial { get; set; }
    public decimal CardToCardRoundingStepRial { get; set; }
    public int QuoteExpiryMinutes { get; set; }
    public bool EnableUrlPriceDetection { get; set; }
    public List<string> AllowedDomains { get; set; } = new();
    public int EstimatedDeliveryDaysMin { get; set; }
    public int EstimatedDeliveryDaysMax { get; set; }
    public string? TermsAndDisclaimer { get; set; }
    public string? BankTransferInstructions { get; set; }
    public List<ProxyOrderWeightPresetDto> WeightPresets { get; set; } = new();
    public List<string> PopularStores { get; set; } = new();
}

public sealed class ProxyOrderSettingsDto
{
    public string AllowedCurrenciesCsv { get; set; } = "TRY,USD,EUR";
    public decimal DefaultServiceFeePercent { get; set; }
    public decimal MinServiceFeeRial { get; set; }
    public decimal EstimatedShippingBaseRial { get; set; }
    public decimal InternationalShippingPerKgRial { get; set; }
    public decimal CardToCardRoundingStepRial { get; set; }
    public int QuoteExpiryMinutes { get; set; }
    public bool EnableUrlPriceDetection { get; set; }
    public string? AllowedDomainsCsv { get; set; }
    public int EstimatedDeliveryDaysMin { get; set; }
    public int EstimatedDeliveryDaysMax { get; set; }
    public string? TermsAndDisclaimer { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class InspectProxyUrlRequest
{
    public string Url { get; set; } = string.Empty;
}

public sealed class InspectProxyUrlResultDto
{
    public bool Detected { get; set; }
    public string NormalizedUrl { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public string? StoreName { get; set; }
    public string? Title { get; set; }
    public string? ImageUrl { get; set; }
    public decimal? Price { get; set; }
    public string? CurrencyCode { get; set; }
    public string? FallbackReason { get; set; }
    public string? MessageFa { get; set; }
}

public sealed class ProxyQuoteRequest
{
    public string CurrencyCode { get; set; } = "TRY";
    public decimal UnitForeignPrice { get; set; }
    public int Quantity { get; set; } = 1;
    public int EstimatedWeightGrams { get; set; } = 500;
}

public sealed class ProxyQuoteDto
{
    public string CurrencyCode { get; set; } = "TRY";
    public decimal UnitForeignPrice { get; set; }
    public int Quantity { get; set; }
    public decimal ForeignTotal { get; set; }
    public int EstimatedWeightGrams { get; set; }
    public decimal EffectiveRateRial { get; set; }
    public string RateSource { get; set; } = string.Empty;
    public bool RateIsStale { get; set; }
    public decimal ItemsRial { get; set; }
    public decimal ServiceFeePercent { get; set; }
    public decimal ServiceFeeRial { get; set; }
    public decimal EstimatedShippingRial { get; set; }
    public decimal RawTotalRial { get; set; }
    public decimal TotalPayableRial { get; set; }
    public DateTime QuotedAtUtc { get; set; }
    public DateTime QuoteExpiresAtUtc { get; set; }
}

public sealed class CreateProxyOrderDto
{
    public string ProductUrl { get; set; } = string.Empty;
    public string? ProductTitle { get; set; }
    public string? ProductImageUrl { get; set; }
    public string? SelectedSize { get; set; }
    public string? SelectedColor { get; set; }
    public string? CustomerNotes { get; set; }
    public int Quantity { get; set; } = 1;
    public int EstimatedWeightGrams { get; set; } = 500;
    public string CurrencyCode { get; set; } = "TRY";
    public decimal UnitForeignPrice { get; set; }
    public int? AddressId { get; set; }
    public string? ShippingFullName { get; set; }
    public string? ShippingAddress { get; set; }
    public string? ShippingPhoneNumber { get; set; }
    public string? ShippingProvince { get; set; }
    public string? ShippingCity { get; set; }
    public string? ShippingPostalCode { get; set; }
}

public sealed class SubmitProxyReceiptDto
{
    public string Reference { get; set; } = string.Empty;
    public string? ReceiptImageUrl { get; set; }
}

public sealed class ConfirmProxyPaymentDto
{
    public decimal? ReceivedAmountRial { get; set; }
    public string? AdminNote { get; set; }
}

public sealed class RejectProxyReceiptDto
{
    public string Reason { get; set; } = string.Empty;
}

public sealed class AdjustProxyQuoteDto
{
    public decimal? UnitForeignPrice { get; set; }
    public decimal? OverrideRateRial { get; set; }
    public decimal? EstimatedShippingRial { get; set; }
    public decimal? ServiceFeeRial { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool CreditOverpaymentToWallet { get; set; } = true;
}

public sealed class UpdateProxyOrderStatusDto
{
    public ProxyOrderStatus Status { get; set; }
    public string? SourceOrderReference { get; set; }
    public decimal? ActualForeignCost { get; set; }
    public string? InternationalTrackingCode { get; set; }
    public string? DomesticCarrier { get; set; }
    public string? DomesticTrackingCode { get; set; }
    public string? Note { get; set; }
}

public sealed class RefundProxyOrderDto
{
    public decimal? AmountRial { get; set; }
    public bool RefundToWallet { get; set; } = true;
    public string? BankReference { get; set; }
    public string? Reason { get; set; }
}

public sealed class ProxyOrderStatusHistoryDto
{
    public ProxyOrderStatus FromStatus { get; set; }
    public ProxyOrderStatus ToStatus { get; set; }
    public string? Note { get; set; }
    public DateTime ChangedAtUtc { get; set; }
}

public sealed class ProxyOrderDto
{
    public int ProxyOrderId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public int UserId { get; set; }
    public ProxyOrderStatus Status { get; set; }
    public string ProductUrl { get; set; } = string.Empty;
    public string StoreDomain { get; set; } = string.Empty;
    public string? ProductTitle { get; set; }
    public string? ProductImageUrl { get; set; }
    public string? SelectedSize { get; set; }
    public string? SelectedColor { get; set; }
    public string? CustomerNotes { get; set; }
    public int Quantity { get; set; }
    public int EstimatedWeightGrams { get; set; }
    public string CurrencyCode { get; set; } = "TRY";
    public decimal UnitForeignPrice { get; set; }
    public decimal LockedRateRial { get; set; }
    public string RateSource { get; set; } = string.Empty;
    public DateTime RateLockedAtUtc { get; set; }
    public DateTime QuoteExpiresAtUtc { get; set; }
    public decimal ItemsRial { get; set; }
    public decimal ServiceFeeRial { get; set; }
    public decimal EstimatedShippingRial { get; set; }
    public decimal TotalPayableRial { get; set; }
    public decimal? FinalTotalPayableRial { get; set; }
    public decimal EffectivePayableRial { get; set; }
    public string? AdjustmentReason { get; set; }
    public decimal PaidAmountRial { get; set; }
    public decimal RemainingDueRial { get; set; }
    public decimal RefundedAmountRial { get; set; }
    public string? BankTransferReceiptReference { get; set; }
    public string? BankTransferReceiptUrl { get; set; }
    public DateTime? ReceiptSubmittedAtUtc { get; set; }
    public DateTime? PaymentConfirmedAtUtc { get; set; }
    public string? BankTransferInstructions { get; set; }
    public string ShippingFullName { get; set; } = string.Empty;
    public string ShippingAddress { get; set; } = string.Empty;
    public string ShippingPhoneNumber { get; set; } = string.Empty;
    public string? ShippingProvince { get; set; }
    public string? ShippingCity { get; set; }
    public string? ShippingPostalCode { get; set; }
    public string? SourceOrderReference { get; set; }
    public decimal? ActualForeignCost { get; set; }
    public string? InternationalTrackingCode { get; set; }
    public string? DomesticCarrier { get; set; }
    public string? DomesticTrackingCode { get; set; }
    public string? RefundReference { get; set; }
    public string? AdminNotes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public List<ProxyOrderStatusHistoryDto> History { get; set; } = new();
}