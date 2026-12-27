using Application.Entities;

namespace BusinessLogic.DTOs.Catalog;

public sealed class AttributeOptionDto
{
    public int AttributeOptionId { get; set; }
    public int AttributeDefinitionId { get; set; }
    public string Value { get; set; } = string.Empty;
    public string DisplayLabel { get; set; } = string.Empty;
    public string? ColorHex { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; }
}

public sealed class CreateAttributeOptionDto
{
    public string Value { get; set; } = string.Empty;
    public string DisplayLabel { get; set; } = string.Empty;
    public string? ColorHex { get; set; }
    public int DisplayOrder { get; set; }
}

public sealed class AttributeDefinitionDto
{
    public int AttributeDefinitionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AttributeDataType DataType { get; set; }
    public string? Unit { get; set; }
    public bool IsFilterable { get; set; }
    public bool IsVariantAxis { get; set; }
    public bool IsSearchable { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; }
    public List<AttributeOptionDto> Options { get; set; } = new();
}

public sealed class CreateAttributeDefinitionDto
{
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AttributeDataType DataType { get; set; } = AttributeDataType.Text;
    public string? Unit { get; set; }
    public bool IsFilterable { get; set; } = true;
    public bool IsVariantAxis { get; set; }
    public bool IsSearchable { get; set; }
    public int DisplayOrder { get; set; }
    public List<CreateAttributeOptionDto> Options { get; set; } = new();
}

public sealed class UpdateAttributeDefinitionDto
{
    public string DisplayName { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public bool IsFilterable { get; set; } = true;
    public bool IsVariantAxis { get; set; }
    public bool IsSearchable { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CategoryAttributeDto
{
    public int CategoryId { get; set; }
    public int SourceCategoryId { get; set; }
    public bool IsInherited { get; set; }
    public bool IsRequired { get; set; }
    public bool InheritToChildren { get; set; }
    public int DisplayOrder { get; set; }
    public AttributeDefinitionDto Attribute { get; set; } = null!;
}

public sealed class AssignCategoryAttributeDto
{
    public int AttributeDefinitionId { get; set; }
    public bool IsRequired { get; set; }
    public bool InheritToChildren { get; set; } = true;
    public int DisplayOrder { get; set; }
}

public sealed class ProductSpecValueDto
{
    public int ProductSpecValueId { get; set; }
    public int ProductId { get; set; }
    public int AttributeDefinitionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AttributeDataType DataType { get; set; }
    public string? Unit { get; set; }
    public int? AttributeOptionId { get; set; }
    public string? OptionValue { get; set; }
    public string? OptionLabel { get; set; }
    public string? ColorHex { get; set; }
    public string? TextValue { get; set; }
    public decimal? NumberValue { get; set; }
    public bool? BoolValue { get; set; }
}

public sealed class SetProductSpecItemDto
{
    public int AttributeDefinitionId { get; set; }
    public int? AttributeOptionId { get; set; }
    public string? TextValue { get; set; }
    public decimal? NumberValue { get; set; }
    public bool? BoolValue { get; set; }
}

public sealed class SetProductSpecsDto
{
    public List<SetProductSpecItemDto> Specs { get; set; } = new();
}

public sealed class ApplyCatalogPresetResultDto
{
    public string PresetName { get; set; } = string.Empty;
    public int CategoriesCreated { get; set; }
    public int AttributesCreated { get; set; }
    public int OptionsCreated { get; set; }
    public int CategoryMappingsCreated { get; set; }
}