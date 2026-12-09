using Application.Entities;
using AutoMapper;
using BusinessLogic.DTOs.Payout;

namespace BusinessLogic.Profiles;

public class PayoutProfile : Profile
{
    public PayoutProfile()
    {
        CreateMap<SellerPayout, SellerPayoutDto>();
    }
}
