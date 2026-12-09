using System.Linq;
using Application.Entities;
using AutoMapper;
using BusinessLogic.DTOs.Order;
using BusinessLogic.Common.Mapping;

namespace BusinessLogic.Profiles;

public class OrderProfile : Profile
{
    public OrderProfile()
    {
        CreateMap<Order, OrderDto>();

        CreateMap<OrderDto, Order>()
            .ConfigureDbDestination()
            .ForMember(d => d.CustomerId, opt => opt.Ignore())
            .ForMember(d => d.ShippingMethodId, opt => opt.Ignore())
            .ForMember(d => d.CouponId, opt => opt.Ignore())
            .ForMember(d => d.IdempotencyKey, opt => opt.Ignore())
            .ForMember(d => d.CouponQuotaRefunded, opt => opt.Ignore());

        CreateMap<Order, OrderDetailsDto>()
            .ForMember(dest => dest.Items, opt => opt.MapFrom(src => src.OrderItems))
            // Batch 62: این‌ها در سرویس از گروه‌ها و پرداخت‌ها ساخته می‌شوند.
            .ForMember(dest => dest.Groups, opt => opt.Ignore())
            .ForMember(dest => dest.Payment, opt => opt.Ignore())
            .ForMember(dest => dest.CanCancel, opt => opt.Ignore())
            .ForMember(dest => dest.CanRequestReturn, opt => opt.Ignore())
            .ForMember(dest => dest.ReturnDeadlineUtc, opt => opt.Ignore())
            .ForMember(dest => dest.InvoiceNumber, opt => opt.MapFrom(src => src.Invoice != null ? src.Invoice.InvoiceNumber : null))
            .ForMember(dest => dest.IsPaid, opt => opt.MapFrom(src => src.Invoice != null && src.Invoice.Payments != null && src.Invoice.Payments.Any(p => p.State == PaymentState.Succeeded)));

        CreateMap<OrderDetailsDto, Order>()
            .ConfigureDbDestination()
            .ForMember(d => d.CustomerId, opt => opt.Ignore())
            .ForMember(d => d.ShippingMethodId, opt => opt.Ignore())
            .ForMember(d => d.CouponId, opt => opt.Ignore())
            .ForMember(d => d.IdempotencyKey, opt => opt.Ignore())
            .ForMember(d => d.CouponQuotaRefunded, opt => opt.Ignore());
    }
}
