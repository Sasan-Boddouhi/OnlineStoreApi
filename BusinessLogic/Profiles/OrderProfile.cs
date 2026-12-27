using Application.Entities;
using AutoMapper;
using BusinessLogic.Common.Mapping;
using BusinessLogic.DTOs.Order;
using System.Linq;

namespace BusinessLogic.Profiles;

public class OrderProfile : Profile
{
    public OrderProfile()
    {
        CreateMap<Order, OrderDto>()
            .ForMember(dest => dest.BankTransferReceiptUrl, opt => opt.MapFrom(src => FormatReceiptUrl(src)));

        CreateMap<OrderDto, Order>()
            .ConfigureDbDestination()
            .ForMember(d => d.CustomerId, opt => opt.Ignore())
            .ForMember(d => d.ShippingMethodId, opt => opt.Ignore())
            .ForMember(d => d.CouponId, opt => opt.Ignore())
            .ForMember(d => d.IdempotencyKey, opt => opt.Ignore())
            .ForMember(d => d.CouponQuotaRefunded, opt => opt.Ignore())
            .ForMember(d => d.WalletAmountUsed, opt => opt.Ignore())
            .ForMember(d => d.WalletRefunded, opt => opt.Ignore())
            .ForMember(d => d.PaymentMethod, opt => opt.Ignore())
            .ForMember(d => d.BankTransferReceiptReference, opt => opt.Ignore())
            .ForMember(d => d.BankTransferReceiptUrl, opt => opt.Ignore())
            .ForMember(d => d.BankTransferSubmittedAtUtc, opt => opt.Ignore())
            .ForMember(d => d.StatusHistory, opt => opt.Ignore());

        CreateMap<Order, OrderDetailsDto>()
            .ForMember(dest => dest.BankTransferReceiptUrl, opt => opt.MapFrom(src => FormatReceiptUrl(src)))
            .ForMember(dest => dest.Items, opt => opt.MapFrom(src => src.OrderItems))
            // Batch 62: این‌ها در سرویس از گروه‌ها و پرداخت‌ها ساخته می‌شوند.
            .ForMember(dest => dest.Groups, opt => opt.Ignore())
            .ForMember(dest => dest.Payment, opt => opt.Ignore())
            .ForMember(dest => dest.CanCancel, opt => opt.Ignore())
            .ForMember(dest => dest.CanRequestReturn, opt => opt.Ignore())
            .ForMember(dest => dest.ReturnDeadlineUtc, opt => opt.Ignore())
            .ForMember(dest => dest.InvoiceNumber, opt => opt.MapFrom(src => src.Invoice != null ? src.Invoice.InvoiceNumber : null))
            .ForMember(dest => dest.IsPaid, opt => opt.MapFrom(src =>
                (src.PaidAtUtc != null && ((src.WalletAmountUsed >= src.TotalAmount && src.TotalAmount > 0m) || src.PaymentMethod == OrderPaymentMethod.BankTransfer || src.PaymentMethod == OrderPaymentMethod.CashOnDelivery))
                || (src.Invoice != null && src.Invoice.Payments != null && src.Invoice.Payments.Any(p => p.State == PaymentState.Succeeded))));

        CreateMap<OrderDetailsDto, Order>()
            .ConfigureDbDestination()
            .ForMember(d => d.CustomerId, opt => opt.Ignore())
            .ForMember(d => d.ShippingMethodId, opt => opt.Ignore())
            .ForMember(d => d.CouponId, opt => opt.Ignore())
            .ForMember(d => d.IdempotencyKey, opt => opt.Ignore())
            .ForMember(d => d.CouponQuotaRefunded, opt => opt.Ignore())
            .ForMember(d => d.WalletAmountUsed, opt => opt.Ignore())
            .ForMember(d => d.WalletRefunded, opt => opt.Ignore())
            .ForMember(d => d.PaymentMethod, opt => opt.Ignore())
            .ForMember(d => d.BankTransferReceiptReference, opt => opt.Ignore())
            .ForMember(d => d.BankTransferReceiptUrl, opt => opt.Ignore())
            .ForMember(d => d.BankTransferSubmittedAtUtc, opt => opt.Ignore())
            .ForMember(d => d.StatusHistory, opt => opt.Ignore());
    }

    internal static string? FormatReceiptUrl(Order src)
        => src.BankTransferReceiptUrl is { } url && url.StartsWith("private:", System.StringComparison.Ordinal)
            ? $"/api/v1/orders/{src.OrderId}/bank-transfer/receipt/file"
            : src.BankTransferReceiptUrl;
}