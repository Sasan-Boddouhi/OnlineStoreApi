using BusinessLogic.DTOs.Product;

namespace OnlineStore.Tests.Shared.Builders;

public class ProductBuilder
{
    private string _name = "Test Product";
    private string? _description = "Test desc";
    private int _subcategoryId = 1;

    public ProductBuilder WithName(string name)
    {
        _name = name;
        return this;
    }

    public ProductBuilder WithSubcategoryId(int id)
    {
        _subcategoryId = id;
        return this;
    }

    public CreateProductDto BuildCreateDto()
    {
        // Batch 61: قیمت دیگر روی محصول نیست؛ روی پیشنهاد فروش (Listing) گذاشته می‌شود.
        return new CreateProductDto
        {
            Name = _name,
            Description = _description,
            SubcategoryId = _subcategoryId
        };
    }
}