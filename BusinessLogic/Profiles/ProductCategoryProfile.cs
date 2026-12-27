using Application.Entities;
using AutoMapper;
using BusinessLogic.Common.Mapping;
using BusinessLogic.DTOs.ProductCategory;

namespace BusinessLogic.Profiles;

public class ProductCategoryProfile : Profile
{
    public ProductCategoryProfile()
    {
        CreateMap<ProductCategory, ProductCategoryDto>()
            .ForMember(dest => dest.Name, opt => opt.MapFrom(src => src.CategoryName))
            .ForMember(dest => dest.ProductCategoryId, opt => opt.MapFrom(src => src.CategoryId))
            .ForMember(dest => dest.Breadcrumbs, opt => opt.Ignore());

        CreateMap<CreateProductCategoryDto, ProductCategory>()
            .ConfigureDbDestination()
            .ForMember(dest => dest.CategoryId, opt => opt.Ignore())
            .ForMember(dest => dest.IsActive, opt => opt.Ignore())
            .ForMember(dest => dest.Slug, opt => opt.Ignore())
            .ForMember(dest => dest.MaterializedPath, opt => opt.Ignore())
            .ForMember(dest => dest.Depth, opt => opt.Ignore())
            .ForMember(dest => dest.CategoryName, opt => opt.MapFrom(src => src.Name));

        CreateMap<UpdateProductCategoryDto, ProductCategory>()
            .ConfigureDbDestination()
            .ForMember(dest => dest.IsActive, opt => opt.Ignore())
            .ForMember(dest => dest.ParentCategoryId, opt => opt.Ignore())
            .ForMember(dest => dest.Slug, opt => opt.Ignore())
            .ForMember(dest => dest.MaterializedPath, opt => opt.Ignore())
            .ForMember(dest => dest.Depth, opt => opt.Ignore())
            .ForMember(dest => dest.Description, opt =>
            {
                opt.PreCondition(src => src.Description != null);
                opt.MapFrom(src => src.Description);
            })
            .ForMember(dest => dest.DisplayOrder, opt =>
            {
                opt.PreCondition(src => src.DisplayOrder.HasValue);
                opt.MapFrom(src => src.DisplayOrder!.Value);
            })
            .ForMember(dest => dest.ImageUrl, opt =>
            {
                opt.PreCondition(src => src.ImageUrl != null);
                opt.MapFrom(src => src.ImageUrl);
            })
            .ForMember(dest => dest.IconUrl, opt =>
            {
                opt.PreCondition(src => src.IconUrl != null);
                opt.MapFrom(src => src.IconUrl);
            })
            .ForMember(dest => dest.MetaTitle, opt =>
            {
                opt.PreCondition(src => src.MetaTitle != null);
                opt.MapFrom(src => src.MetaTitle);
            })
            .ForMember(dest => dest.MetaDescription, opt =>
            {
                opt.PreCondition(src => src.MetaDescription != null);
                opt.MapFrom(src => src.MetaDescription);
            })
            .ForMember(dest => dest.CategoryId, opt => opt.MapFrom(src => src.ProductCategoryId))
            .ForMember(dest => dest.CategoryName, opt => opt.MapFrom(src => src.Name));

        CreateMap<ProductCategoryDto, UpdateProductCategoryDto>()
            .ForMember(dest => dest.ClearParent, opt => opt.Ignore())
            .ReverseMap();
    }
}