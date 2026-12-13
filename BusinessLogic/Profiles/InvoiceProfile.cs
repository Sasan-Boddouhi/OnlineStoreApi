using Application.Entities;
using AutoMapper;
using BusinessLogic.DTOs.Invoice;

namespace BusinessLogic.Profiles;

public class InvoiceProfile : Profile
{
    public InvoiceProfile()
    {
        CreateMap<Invoice, OrderReceiptDto>()
            .ForMember(dest => dest.ReceiptId, opt => opt.MapFrom(src => src.InvoiceId))
            .ForMember(dest => dest.ReceiptNumber, opt => opt.MapFrom(src => src.InvoiceNumber))
            .ForMember(dest => dest.IssuedAtUtc, opt => opt.MapFrom(src => src.InvoiceDate))
            .ForMember(dest => dest.PaidAtUtc, opt => opt.MapFrom(src => src.PaidDate))
            .ForMember(dest => dest.OrderNumber, opt => opt.MapFrom(src => src.Order != null ? src.Order.OrderNumber : string.Empty))
            .ForMember(dest => dest.PaidAmount, opt => opt.Ignore())
            .ForMember(dest => dest.PaymentReference, opt => opt.Ignore())
            .ForMember(dest => dest.Groups, opt => opt.Ignore());
    }
}
