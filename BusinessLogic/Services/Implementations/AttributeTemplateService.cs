using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Catalog;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 16 (Batch 96) — پیاده‌سازی قالب ویژگی‌های دسته‌بندی (با ارث‌بری در درخت)،
/// مشخصات فنی محصول و پریست‌های آمادهٔ صنفی.
/// </summary>
public sealed class AttributeTemplateService : IAttributeTemplateService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICacheService? _cache;
    private readonly ILogger<AttributeTemplateService> _logger;

    public AttributeTemplateService(
        IUnitOfWork unitOfWork,
        ILogger<AttributeTemplateService> logger,
        ICacheService? cache = null)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
        _cache = cache;
    }

    #region Attribute Definitions & Options

    public async Task<IReadOnlyList<AttributeDefinitionDto>> GetAllDefinitionsAsync(
        bool? isVariantAxis = null,
        bool? isFilterable = null,
        CancellationToken cancellationToken = default)
    {
        var spec = new Spec<AttributeDefinition>()
            .Where(a => a.IsActive)
            .Include(a => a.Options)
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.DisplayName);

        if (isVariantAxis.HasValue)
            spec.Where(a => a.IsVariantAxis == isVariantAxis.Value);

        if (isFilterable.HasValue)
            spec.Where(a => a.IsFilterable == isFilterable.Value);

        var items = await _unitOfWork.Repository<AttributeDefinition>().ListAsync(spec, cancellationToken);
        return items.Select(MapDefinition).ToList();
    }

    public async Task<AttributeDefinitionDto?> GetDefinitionByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _unitOfWork.Repository<AttributeDefinition>()
            .FirstOrDefaultAsync(
                new Spec<AttributeDefinition>().Where(a => a.AttributeDefinitionId == id).Include(a => a.Options),
                cancellationToken);

        return entity is null ? null : MapDefinition(entity);
    }

    public async Task<AttributeDefinitionDto> CreateDefinitionAsync(
        CreateAttributeDefinitionDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var normalizedCode = dto.Code.Trim().ToLowerInvariant();
        var repo = _unitOfWork.Repository<AttributeDefinition>();
        if (await repo.AnyAsync(a => a.Code == normalizedCode, cancellationToken))
            throw new ConflictException($"ویژگی با کد «{normalizedCode}» قبلاً ثبت شده است.", "ATTRIBUTE_CODE_DUPLICATE");

        var entity = new AttributeDefinition
        {
            Code = normalizedCode,
            DisplayName = dto.DisplayName.Trim(),
            DataType = dto.DataType,
            Unit = string.IsNullOrWhiteSpace(dto.Unit) ? null : dto.Unit.Trim(),
            IsFilterable = dto.IsFilterable,
            IsVariantAxis = dto.IsVariantAxis,
            IsSearchable = dto.IsSearchable,
            DisplayOrder = dto.DisplayOrder,
            IsActive = true
        };

        await repo.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (dto.Options.Count > 0)
        {
            var seenValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var optionRepo = _unitOfWork.Repository<AttributeOption>();
            foreach (var opt in dto.Options)
            {
                var val = opt.Value.Trim();
                if (!seenValues.Add(val))
                    throw new ConflictException($"گزینهٔ تکراری «{val}» در ورودی ویژگی.", "ATTRIBUTE_OPTION_DUPLICATE");

                var optionEntity = new AttributeOption
                {
                    AttributeDefinitionId = entity.AttributeDefinitionId,
                    Value = val,
                    DisplayLabel = opt.DisplayLabel.Trim(),
                    ColorHex = string.IsNullOrWhiteSpace(opt.ColorHex) ? null : opt.ColorHex.Trim().ToUpperInvariant(),
                    DisplayOrder = opt.DisplayOrder,
                    IsActive = true
                };
                await optionRepo.AddAsync(optionEntity, cancellationToken);
                entity.Options.Add(optionEntity);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return MapDefinition(entity);
    }

    public async Task<AttributeDefinitionDto?> UpdateDefinitionAsync(
        int id,
        UpdateAttributeDefinitionDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var repo = _unitOfWork.Repository<AttributeDefinition>();
        var entity = await repo.FirstOrDefaultAsync(
            new Spec<AttributeDefinition>()
                .Where(a => a.AttributeDefinitionId == id)
                .Include(a => a.Options)
                .AsTracking(),
            cancellationToken);

        if (entity is null)
            return null;

        entity.DisplayName = dto.DisplayName.Trim();
        entity.Unit = string.IsNullOrWhiteSpace(dto.Unit) ? null : dto.Unit.Trim();
        entity.IsFilterable = dto.IsFilterable;
        entity.IsVariantAxis = dto.IsVariantAxis;
        entity.IsSearchable = dto.IsSearchable;
        entity.DisplayOrder = dto.DisplayOrder;
        entity.IsActive = dto.IsActive;

        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapDefinition(entity);
    }

    public async Task<bool> DeleteDefinitionAsync(int id, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<AttributeDefinition>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return false;

        var usedInSpecs = await _unitOfWork.Repository<ProductSpecValue>()
            .AnyAsync(v => v.AttributeDefinitionId == id, cancellationToken);
        if (usedInSpecs)
            throw new ConflictException("این ویژگی در مشخصات محصولات استفاده شده و قابل حذف نیست.", "ATTRIBUTE_IN_USE");

        var usedInCategories = await _unitOfWork.Repository<CategoryAttribute>()
            .AnyAsync(ca => ca.AttributeDefinitionId == id, cancellationToken);
        if (usedInCategories)
            throw new ConflictException("این ویژگی به یک یا چند دسته‌بندی متصل است؛ ابتدا اتصال آن را حذف کنید.", "ATTRIBUTE_ASSIGNED_TO_CATEGORY");

        var attrValueRepo = _unitOfWork.Repository<ProductAttributeValue>();
        if (attrValueRepo is not null
            && await attrValueRepo.AnyAsync(
                v => v.AttributeDefinitionId == id
                     || (v.AttributeOptionId != null && v.AttributeOption != null && v.AttributeOption.AttributeDefinitionId == id),
                cancellationToken))
        {
            throw new ConflictException("این ویژگی در مقادیر واریانت محصولات استفاده شده و قابل حذف نیست.", "ATTRIBUTE_IN_USE");
        }

        repo.Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<AttributeOptionDto> AddOptionAsync(
        int attributeDefinitionId,
        CreateAttributeOptionDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var def = await _unitOfWork.Repository<AttributeDefinition>().GetByIdAsync(attributeDefinitionId, cancellationToken)
            ?? throw new NotFoundException("تعریف ویژگی یافت نشد.", "ATTRIBUTE_NOT_FOUND");

        var val = dto.Value.Trim();
        var optionRepo = _unitOfWork.Repository<AttributeOption>();
        if (await optionRepo.AnyAsync(o => o.AttributeDefinitionId == def.AttributeDefinitionId && o.Value == val, cancellationToken))
            throw new ConflictException($"گزینهٔ «{val}» از قبل برای این ویژگی وجود دارد.", "ATTRIBUTE_OPTION_DUPLICATE");

        var option = new AttributeOption
        {
            AttributeDefinitionId = def.AttributeDefinitionId,
            Value = val,
            DisplayLabel = dto.DisplayLabel.Trim(),
            ColorHex = string.IsNullOrWhiteSpace(dto.ColorHex) ? null : dto.ColorHex.Trim().ToUpperInvariant(),
            DisplayOrder = dto.DisplayOrder,
            IsActive = true
        };

        await optionRepo.AddAsync(option, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapOption(option);
    }

    public async Task<bool> DeleteOptionAsync(
        int attributeDefinitionId,
        int optionId,
        CancellationToken cancellationToken = default)
    {
        var optionRepo = _unitOfWork.Repository<AttributeOption>();
        var option = await optionRepo.FirstOrDefaultAsync(
            new Spec<AttributeOption>().Where(o => o.AttributeOptionId == optionId && o.AttributeDefinitionId == attributeDefinitionId),
            cancellationToken);

        if (option is null)
            return false;

        if (await _unitOfWork.Repository<ProductSpecValue>().AnyAsync(v => v.AttributeOptionId == optionId, cancellationToken))
            throw new ConflictException("این گزینه در مشخصات محصولات استفاده شده و قابل حذف نیست.", "ATTRIBUTE_OPTION_IN_USE");

        var attrValueRepo = _unitOfWork.Repository<ProductAttributeValue>();
        if (attrValueRepo is not null
            && await attrValueRepo.AnyAsync(v => v.AttributeOptionId == optionId, cancellationToken))
        {
            throw new ConflictException("این گزینه در مقادیر واریانت محصولات استفاده شده و قابل حذف نیست.", "ATTRIBUTE_OPTION_IN_USE");
        }

        optionRepo.Delete(option);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    #endregion

    #region Category Attribute Templates (with Tree Inheritance)

    public async Task<IReadOnlyList<CategoryAttributeDto>> GetCategoryAttributesAsync(
        int categoryId,
        bool includeInherited = true,
        CancellationToken cancellationToken = default)
    {
        var category = await _unitOfWork.Repository<ProductCategory>().GetByIdAsync(categoryId, cancellationToken)
            ?? throw new NotFoundException("دسته‌بندی یافت نشد.", "CATEGORY_NOT_FOUND");

        var ancestorIds = includeInherited
            ? await ResolveAncestorChainOrderedRootToLeafAsync(category, cancellationToken)
            : new List<int> { categoryId };

        var mappings = await _unitOfWork.Repository<CategoryAttribute>()
            .ListAsync(
                new Spec<CategoryAttribute>()
                    .Where(ca => ancestorIds.Contains(ca.CategoryId)),
                cancellationToken);

        var attrIds = mappings.Select(m => m.AttributeDefinitionId).Distinct().ToList();
        var attrsById = attrIds.Count == 0
            ? new Dictionary<int, AttributeDefinition>()
            : (await _unitOfWork.Repository<AttributeDefinition>()
                .ListAsync(
                    new Spec<AttributeDefinition>()
                        .Where(a => attrIds.Contains(a.AttributeDefinitionId) && a.IsActive)
                        .Include(a => a.Options),
                    cancellationToken))
                .ToDictionary(a => a.AttributeDefinitionId);

        // ارث‌بری از ریشه به برگ: اگر گرهٔ فرزند همان ویژگی را دوباره نگاشت کند، تنظیمات فرزند اولویت دارد.
        var effective = new Dictionary<int, CategoryAttributeDto>();
        foreach (var nodeId in ancestorIds)
        {
            var isSelf = nodeId == categoryId;
            foreach (var m in mappings.Where(x => x.CategoryId == nodeId && (isSelf || x.InheritToChildren)))
            {
                if (!attrsById.TryGetValue(m.AttributeDefinitionId, out var attr))
                    continue;

                effective[m.AttributeDefinitionId] = new CategoryAttributeDto
                {
                    CategoryId = categoryId,
                    SourceCategoryId = m.CategoryId,
                    IsInherited = !isSelf,
                    IsRequired = m.IsRequired,
                    InheritToChildren = m.InheritToChildren,
                    DisplayOrder = m.DisplayOrder,
                    Attribute = MapDefinition(attr)
                };
            }
        }

        return effective.Values
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.Attribute.DisplayOrder)
            .ThenBy(x => x.Attribute.DisplayName)
            .ToList();
    }

    public async Task<CategoryAttributeDto> AssignCategoryAttributeAsync(
        int categoryId,
        AssignCategoryAttributeDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var categoryExists = await _unitOfWork.Repository<ProductCategory>()
            .AnyAsync(c => c.CategoryId == categoryId && c.IsActive, cancellationToken);
        if (!categoryExists)
            throw new NotFoundException("دسته‌بندی یافت نشد.", "CATEGORY_NOT_FOUND");

        var attr = await _unitOfWork.Repository<AttributeDefinition>()
            .FirstOrDefaultAsync(
                new Spec<AttributeDefinition>()
                    .Where(a => a.AttributeDefinitionId == dto.AttributeDefinitionId && a.IsActive)
                    .Include(a => a.Options),
                cancellationToken)
            ?? throw new NotFoundException("تعریف ویژگی یافت نشد.", "ATTRIBUTE_NOT_FOUND");

        var repo = _unitOfWork.Repository<CategoryAttribute>();
        var existing = await repo.FirstOrDefaultAsync(
            new Spec<CategoryAttribute>()
                .Where(ca => ca.CategoryId == categoryId && ca.AttributeDefinitionId == dto.AttributeDefinitionId)
                .AsTracking(),
            cancellationToken);

        if (existing is null)
        {
            existing = new CategoryAttribute
            {
                CategoryId = categoryId,
                AttributeDefinitionId = dto.AttributeDefinitionId,
                IsRequired = dto.IsRequired,
                InheritToChildren = dto.InheritToChildren,
                DisplayOrder = dto.DisplayOrder
            };
            await repo.AddAsync(existing, cancellationToken);
        }
        else
        {
            existing.IsRequired = dto.IsRequired;
            existing.InheritToChildren = dto.InheritToChildren;
            existing.DisplayOrder = dto.DisplayOrder;
            repo.Update(existing);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CategoryAttributeDto
        {
            CategoryId = categoryId,
            SourceCategoryId = categoryId,
            IsInherited = false,
            IsRequired = existing.IsRequired,
            InheritToChildren = existing.InheritToChildren,
            DisplayOrder = existing.DisplayOrder,
            Attribute = MapDefinition(attr)
        };
    }

    public async Task<bool> RemoveCategoryAttributeAsync(
        int categoryId,
        int attributeDefinitionId,
        CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<CategoryAttribute>();
        var existing = await repo.FirstOrDefaultAsync(
            new Spec<CategoryAttribute>()
                .Where(ca => ca.CategoryId == categoryId && ca.AttributeDefinitionId == attributeDefinitionId),
            cancellationToken);

        if (existing is null)
            return false;

        repo.Delete(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    #endregion

    #region Product Specifications

    public async Task<IReadOnlyList<ProductSpecValueDto>> GetProductSpecsAsync(
        int productId,
        CancellationToken cancellationToken = default)
    {
        var productExists = await _unitOfWork.Repository<Product>()
            .AnyAsync(p => p.ProductId == productId && p.IsActive, cancellationToken);
        if (!productExists)
            throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        return await LoadProductSpecDtosAsync(productId, cancellationToken);
    }

    public async Task<IReadOnlyList<ProductSpecValueDto>> SetProductSpecsAsync(
        int productId,
        SetProductSpecsDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var productExists = await _unitOfWork.Repository<Product>()
            .AnyAsync(p => p.ProductId == productId && p.IsActive, cancellationToken);
        if (!productExists)
            throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var attrIds = dto.Specs.Select(s => s.AttributeDefinitionId).Distinct().ToList();
        var definitions = attrIds.Count == 0
            ? new Dictionary<int, AttributeDefinition>()
            : (await _unitOfWork.Repository<AttributeDefinition>()
                .ListAsync(
                    new Spec<AttributeDefinition>()
                        .Where(a => attrIds.Contains(a.AttributeDefinitionId) && a.IsActive)
                        .Include(a => a.Options),
                    cancellationToken))
                .ToDictionary(a => a.AttributeDefinitionId);

        var newRows = new List<ProductSpecValue>(dto.Specs.Count);
        var singleValueSeen = new HashSet<int>();

        foreach (var item in dto.Specs)
        {
            if (!definitions.TryGetValue(item.AttributeDefinitionId, out var def))
                throw new UnprocessableEntityException(
                    $"ویژگی با شناسهٔ {item.AttributeDefinitionId} یافت نشد یا غیرفعال است.",
                    "INVALID_ATTRIBUTE");

            if (def.DataType != AttributeDataType.MultiSelect && !singleValueSeen.Add(def.AttributeDefinitionId))
                throw new UnprocessableEntityException(
                    $"ویژگی «{def.DisplayName}» چندمقداری نیست و فقط یک مقدار می‌پذیرد.",
                    "DUPLICATE_SINGLE_SPEC");

            var row = BuildValidatedSpecRow(productId, def, item);
            newRows.Add(row);
        }

        var specRepo = _unitOfWork.Repository<ProductSpecValue>();
        var existing = await specRepo.ListAsync(
            new Spec<ProductSpecValue>().Where(v => v.ProductId == productId).AsTracking(),
            cancellationToken);

        foreach (var old in existing)
            specRepo.Delete(old);

        foreach (var row in newRows)
            await specRepo.AddAsync(row, cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (_cache is not null)
        {
            await _cache.RemoveAsync($"products:{productId}", cancellationToken);
            await _cache.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
        }

        return await LoadProductSpecDtosAsync(productId, cancellationToken);
    }

    #endregion

    #region Niche Catalog Presets (Clothing / Tools)

    public async Task<ApplyCatalogPresetResultDto> ApplyCatalogPresetAsync(
        string presetName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(presetName))
            throw new BusinessException("نام پریست الزامی است.", "UNKNOWN_CATALOG_PRESET");

        var key = presetName.Trim().ToLowerInvariant();
        var preset = key switch
        {
            "clothing" => BuildClothingPreset(),
            "tools" => BuildToolsPreset(),
            "electronics" => BuildElectronicsPreset(),
            "cosmetics" => BuildCosmeticsPreset(),
            "home" => BuildHomePreset(),
            _ => throw new BusinessException(
                "پریست درخواستی پشتیبانی نمی‌شود. مقادیر مجاز: clothing, tools, electronics, cosmetics, home",
                "UNKNOWN_CATALOG_PRESET")
        };

        var result = new ApplyCatalogPresetResultDto { PresetName = key };
        var categoryByKey = new Dictionary<string, ProductCategory>(StringComparer.OrdinalIgnoreCase);

        // 1) Categories (idempotent by Slug)
        var catRepo = _unitOfWork.Repository<ProductCategory>();
        foreach (var catSpec in preset.Categories)
        {
            var existing = await catRepo.FirstOrDefaultAsync(
                new Spec<ProductCategory>().Where(c => c.Slug == catSpec.Slug),
                cancellationToken);

            if (existing is not null)
            {
                categoryByKey[catSpec.Key] = existing;
                continue;
            }

            ProductCategory? parent = catSpec.ParentKey is not null ? categoryByKey[catSpec.ParentKey] : null;
            var name = await ResolveUniqueCategoryNameAsync(catSpec.Name, cancellationToken);
            var entity = new ProductCategory
            {
                CategoryName = name,
                Slug = catSpec.Slug,
                ParentCategoryId = parent?.CategoryId,
                Depth = parent is null ? 0 : parent.Depth + 1,
                DisplayOrder = catSpec.DisplayOrder,
                MaterializedPath = "/",
                IsActive = true
            };
            await catRepo.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            var parentPath = parent is null ? "/" : parent.MaterializedPath;
            entity.MaterializedPath = $"{parentPath}{entity.CategoryId}/";
            catRepo.Update(entity);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            categoryByKey[catSpec.Key] = entity;
            result.CategoriesCreated++;
        }

        // 2) Attribute Definitions + Options (idempotent by Code / Option Value)
        var attrByCode = new Dictionary<string, AttributeDefinition>(StringComparer.OrdinalIgnoreCase);
        var attrRepo = _unitOfWork.Repository<AttributeDefinition>();
        var optRepo = _unitOfWork.Repository<AttributeOption>();

        foreach (var attrSpec in preset.Attributes)
        {
            var existing = await attrRepo.FirstOrDefaultAsync(
                new Spec<AttributeDefinition>().Where(a => a.Code == attrSpec.Code).Include(a => a.Options),
                cancellationToken);

            if (existing is null)
            {
                existing = new AttributeDefinition
                {
                    Code = attrSpec.Code,
                    DisplayName = attrSpec.DisplayName,
                    DataType = attrSpec.DataType,
                    Unit = attrSpec.Unit,
                    IsFilterable = attrSpec.IsFilterable,
                    IsVariantAxis = attrSpec.IsVariantAxis,
                    IsSearchable = attrSpec.IsSearchable,
                    DisplayOrder = attrSpec.DisplayOrder,
                    IsActive = true
                };
                await attrRepo.AddAsync(existing, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                result.AttributesCreated++;
            }

            var existingValues = existing.Options.Select(o => o.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var order = 1;
            foreach (var (val, label, hex) in attrSpec.Options)
            {
                if (existingValues.Contains(val))
                {
                    order++;
                    continue;
                }

                await optRepo.AddAsync(new AttributeOption
                {
                    AttributeDefinitionId = existing.AttributeDefinitionId,
                    Value = val,
                    DisplayLabel = label,
                    ColorHex = hex,
                    DisplayOrder = order++,
                    IsActive = true
                }, cancellationToken);
                result.OptionsCreated++;
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            attrByCode[attrSpec.Code] = existing;
        }

        // 3) Category-Attribute Mappings (idempotent)
        var mapRepo = _unitOfWork.Repository<CategoryAttribute>();
        foreach (var mapping in preset.Mappings)
        {
            var cat = categoryByKey[mapping.CategoryKey];
            var attr = attrByCode[mapping.AttributeCode];

            var exists = await mapRepo.AnyAsync(
                ca => ca.CategoryId == cat.CategoryId && ca.AttributeDefinitionId == attr.AttributeDefinitionId,
                cancellationToken);
            if (exists)
                continue;

            await mapRepo.AddAsync(new CategoryAttribute
            {
                CategoryId = cat.CategoryId,
                AttributeDefinitionId = attr.AttributeDefinitionId,
                IsRequired = mapping.IsRequired,
                InheritToChildren = mapping.InheritToChildren,
                DisplayOrder = mapping.DisplayOrder
            }, cancellationToken);
            result.CategoryMappingsCreated++;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (_cache is not null)
        {
            await _cache.RemoveAsync("categories:all", cancellationToken);
            await _cache.RemoveAsync("categories:tree", cancellationToken);
        }

        _logger.LogInformation(
            "Applied catalog preset {Preset}: Categories={Categories}, Attributes={Attributes}, Options={Options}, Mappings={Mappings}",
            key, result.CategoriesCreated, result.AttributesCreated, result.OptionsCreated, result.CategoryMappingsCreated);

        return result;
    }

    #endregion

    #region Helpers & Preset Definitions

    private async Task<List<int>> ResolveAncestorChainOrderedRootToLeafAsync(
        ProductCategory leaf,
        CancellationToken cancellationToken)
    {
        var ids = new List<int>();
        if (!string.IsNullOrWhiteSpace(leaf.MaterializedPath) && leaf.MaterializedPath.Length > 1)
        {
            foreach (var part in leaf.MaterializedPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, out var id))
                    ids.Add(id);
            }
        }

        if (ids.Count > 0 && ids[^1] == leaf.CategoryId)
            return ids;

        // Fallback via ParentCategoryId chain
        ids.Clear();
        var visited = new HashSet<int>();
        ProductCategory? current = leaf;
        var guard = 0;
        var repo = _unitOfWork.Repository<ProductCategory>();
        while (current is not null && visited.Add(current.CategoryId) && guard++ < 16)
        {
            ids.Add(current.CategoryId);
            current = current.ParentCategoryId.HasValue
                ? await repo.GetByIdAsync(current.ParentCategoryId.Value, cancellationToken)
                : null;
        }

        ids.Reverse();
        return ids;
    }

    private static ProductSpecValue BuildValidatedSpecRow(int productId, AttributeDefinition def, SetProductSpecItemDto item)
    {
        var row = new ProductSpecValue
        {
            ProductId = productId,
            AttributeDefinitionId = def.AttributeDefinitionId
        };

        switch (def.DataType)
        {
            case AttributeDataType.Select:
            case AttributeDataType.MultiSelect:
            case AttributeDataType.ColorSwatch:
                if (!item.AttributeOptionId.HasValue)
                    throw new UnprocessableEntityException(
                        $"برای ویژگی انتخابی «{def.DisplayName}» ارسال AttributeOptionId الزامی است.",
                        "SPEC_OPTION_REQUIRED");

                var option = def.Options.FirstOrDefault(o => o.AttributeOptionId == item.AttributeOptionId.Value && o.IsActive);
                if (option is null)
                    throw new UnprocessableEntityException(
                        $"گزینهٔ انتخاب‌شده متعلق به ویژگی «{def.DisplayName}» نیست.",
                        "INVALID_ATTRIBUTE_OPTION");

                row.AttributeOptionId = option.AttributeOptionId;
                break;

            case AttributeDataType.Number:
                if (!item.NumberValue.HasValue)
                    throw new UnprocessableEntityException(
                        $"برای ویژگی عددی «{def.DisplayName}» ارسال NumberValue الزامی است.",
                        "SPEC_NUMBER_REQUIRED");

                row.NumberValue = item.NumberValue.Value;
                break;

            case AttributeDataType.Boolean:
                if (!item.BoolValue.HasValue)
                    throw new UnprocessableEntityException(
                        $"برای ویژگی بولی «{def.DisplayName}» ارسال BoolValue الزامی است.",
                        "SPEC_BOOL_REQUIRED");

                row.BoolValue = item.BoolValue.Value;
                break;

            case AttributeDataType.Text:
            default:
                if (string.IsNullOrWhiteSpace(item.TextValue))
                    throw new UnprocessableEntityException(
                        $"برای ویژگی متنی «{def.DisplayName}» ارسال TextValue الزامی است.",
                        "SPEC_TEXT_REQUIRED");

                row.TextValue = item.TextValue.Trim();
                break;
        }

        return row;
    }

    private async Task<IReadOnlyList<ProductSpecValueDto>> LoadProductSpecDtosAsync(
        int productId,
        CancellationToken cancellationToken)
    {
        var rows = await _unitOfWork.Repository<ProductSpecValue>()
            .ListAsync(
                new Spec<ProductSpecValue>()
                    .Where(v => v.ProductId == productId)
                    .Include(v => v.AttributeDefinition)
                    .Include(v => v.AttributeOption),
                cancellationToken);

        return rows
            .OrderBy(r => r.AttributeDefinition?.DisplayOrder ?? 0)
            .ThenBy(r => r.AttributeDefinition?.DisplayName)
            .ThenBy(r => r.AttributeOption?.DisplayOrder ?? 0)
            .Select(r => new ProductSpecValueDto
            {
                ProductSpecValueId = r.ProductSpecValueId,
                ProductId = r.ProductId,
                AttributeDefinitionId = r.AttributeDefinitionId,
                Code = r.AttributeDefinition?.Code ?? string.Empty,
                DisplayName = r.AttributeDefinition?.DisplayName ?? string.Empty,
                DataType = r.AttributeDefinition?.DataType ?? AttributeDataType.Text,
                Unit = r.AttributeDefinition?.Unit,
                AttributeOptionId = r.AttributeOptionId,
                OptionValue = r.AttributeOption?.Value,
                OptionLabel = r.AttributeOption?.DisplayLabel,
                ColorHex = r.AttributeOption?.ColorHex,
                TextValue = r.TextValue,
                NumberValue = r.NumberValue,
                BoolValue = r.BoolValue
            })
            .ToList();
    }

    private async Task<string> ResolveUniqueCategoryNameAsync(string baseName, CancellationToken cancellationToken)
    {
        var repo = _unitOfWork.Repository<ProductCategory>();
        if (!await repo.AnyAsync(c => c.CategoryName == baseName, cancellationToken))
            return baseName;

        for (var i = 2; i <= 50; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!await repo.AnyAsync(c => c.CategoryName == candidate, cancellationToken))
                return candidate;
        }

        return $"{baseName}-{Guid.NewGuid():N}"[..40];
    }

    private static AttributeDefinitionDto MapDefinition(AttributeDefinition d) => new()
    {
        AttributeDefinitionId = d.AttributeDefinitionId,
        Code = d.Code,
        DisplayName = d.DisplayName,
        DataType = d.DataType,
        Unit = d.Unit,
        IsFilterable = d.IsFilterable,
        IsVariantAxis = d.IsVariantAxis,
        IsSearchable = d.IsSearchable,
        DisplayOrder = d.DisplayOrder,
        IsActive = d.IsActive,
        Options = d.Options
            .Where(o => o.IsActive)
            .OrderBy(o => o.DisplayOrder)
            .ThenBy(o => o.DisplayLabel)
            .Select(MapOption)
            .ToList()
    };

    private static AttributeOptionDto MapOption(AttributeOption o) => new()
    {
        AttributeOptionId = o.AttributeOptionId,
        AttributeDefinitionId = o.AttributeDefinitionId,
        Value = o.Value,
        DisplayLabel = o.DisplayLabel,
        ColorHex = o.ColorHex,
        DisplayOrder = o.DisplayOrder,
        IsActive = o.IsActive
    };

    private sealed record PresetCategory(string Key, string Name, string Slug, string? ParentKey, int DisplayOrder);
    private sealed record PresetAttribute(
        string Code,
        string DisplayName,
        AttributeDataType DataType,
        string? Unit,
        bool IsFilterable,
        bool IsVariantAxis,
        bool IsSearchable,
        int DisplayOrder,
        (string Value, string Label, string? Hex)[] Options);
    private sealed record PresetMapping(string CategoryKey, string AttributeCode, bool IsRequired, bool InheritToChildren, int DisplayOrder);
    private sealed record CatalogPreset(PresetCategory[] Categories, PresetAttribute[] Attributes, PresetMapping[] Mappings);

    private static CatalogPreset BuildClothingPreset() => new(
        Categories: new[]
        {
            new PresetCategory("clothing", "پوشاک", "clothing", null, 1),
            new PresetCategory("men", "پوشاک مردانه", "mens-clothing", "clothing", 1),
            new PresetCategory("women", "پوشاک زنانه", "womens-clothing", "clothing", 2),
            new PresetCategory("tshirts", "تی‌شرت و پولوشرت", "tshirts-polos", "men", 1),
            new PresetCategory("pants", "شلوار و جین", "pants-jeans", "men", 2),
            new PresetCategory("shoes", "کفش", "shoes", "clothing", 3)
        },
        Attributes: new[]
        {
            new PresetAttribute("color", "رنگ", AttributeDataType.ColorSwatch, null, true, true, true, 1, new (string, string, string?)[]
            {
                ("black", "مشکی", "#111827"),
                ("white", "سفید", "#FFFFFF"),
                ("navy", "سرمه‌ای", "#1E3A8A"),
                ("red", "قرمز", "#DC2626"),
                ("green", "سبز", "#16A34A"),
                ("beige", "کرم", "#F5F5DC")
            }),
            new PresetAttribute("size", "سایز", AttributeDataType.Select, null, true, true, false, 2, new (string, string, string?)[]
            {
                ("xs", "XS", null),
                ("s", "S", null),
                ("m", "M", null),
                ("l", "L", null),
                ("xl", "XL", null),
                ("xxl", "XXL", null)
            }),
            new PresetAttribute("fabric", "جنس پارچه", AttributeDataType.Select, null, true, false, true, 3, new (string, string, string?)[]
            {
                ("cotton", "نخ پنبه", null),
                ("linen", "کتان", null),
                ("polyester", "پلی‌استر", null),
                ("denim", "جین", null),
                ("leather", "چرم", null),
                ("wool", "پشمی", null)
            }),
            new PresetAttribute("fit", "قواره (Fit)", AttributeDataType.Select, null, true, false, false, 4, new (string, string, string?)[]
            {
                ("slim", "اسلیم فیت", null),
                ("regular", "رگولار فیت", null),
                ("oversized", "اورسایز", null)
            }),
            new PresetAttribute("season", "فصل مناسب", AttributeDataType.MultiSelect, null, true, false, false, 5, new (string, string, string?)[]
            {
                ("spring", "بهار", null),
                ("summer", "تابستان", null),
                ("autumn", "پاییز", null),
                ("winter", "زمستان", null)
            }),
            new PresetAttribute("gender", "جنسیت", AttributeDataType.Select, null, true, false, false, 6, new (string, string, string?)[]
            {
                ("men", "مردانه", null),
                ("women", "زنانه", null),
                ("unisex", "یونیسکس", null)
            }),
            new PresetAttribute("care_instructions", "نحوهٔ شست‌وشو و نگهداری", AttributeDataType.Text, null, false, false, false, 7, Array.Empty<(string, string, string?)>())
        },
        Mappings: new[]
        {
            new PresetMapping("clothing", "color", true, true, 1),
            new PresetMapping("clothing", "size", true, true, 2),
            new PresetMapping("clothing", "fabric", false, true, 3),
            new PresetMapping("clothing", "fit", false, true, 4),
            new PresetMapping("clothing", "season", false, true, 5),
            new PresetMapping("clothing", "gender", false, true, 6),
            new PresetMapping("clothing", "care_instructions", false, true, 7)
        });

    private static CatalogPreset BuildToolsPreset() => new(
        Categories: new[]
        {
            new PresetCategory("tools", "ابزارآلات", "tools", null, 1),
            new PresetCategory("power-tools", "ابزار برقی و شارژی", "power-tools", "tools", 1),
            new PresetCategory("hand-tools", "ابزار دستی", "hand-tools", "tools", 2),
            new PresetCategory("measuring", "ابزار اندازه‌گیری", "measuring-tools", "tools", 3),
            new PresetCategory("drills", "دریل و پیچ‌گوشتی", "drills-drivers", "power-tools", 1),
            new PresetCategory("grinders", "سنگ فرز و مینی‌فرز", "angle-grinders", "power-tools", 2)
        },
        Attributes: new[]
        {
            new PresetAttribute("power_source", "منبع تغذیه", AttributeDataType.Select, null, true, false, true, 1, new (string, string, string?)[]
            {
                ("corded", "برقی", null),
                ("cordless", "شارژی", null),
                ("pneumatic", "بادی", null),
                ("manual", "دستی", null)
            }),
            new PresetAttribute("wattage", "توان مصرفی", AttributeDataType.Number, "وات", true, false, false, 2, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("voltage", "ولتاژ", AttributeDataType.Select, "ولت", true, true, false, 3, new (string, string, string?)[]
            {
                ("12v", "۱۲ ولت", null),
                ("18v", "۱۸ ولت", null),
                ("20v", "۲۰ ولت", null),
                ("220v", "۲۲۰ ولت", null)
            }),
            new PresetAttribute("torque_nm", "حداکثر گشتاور", AttributeDataType.Number, "نیوتن‌متر", true, false, false, 4, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("chuck_size_mm", "سایز سه‌نظام", AttributeDataType.Select, "میلی‌متر", true, false, false, 5, new (string, string, string?)[]
            {
                ("10mm", "۱۰ میلی‌متر", null),
                ("13mm", "۱۳ میلی‌متر", null),
                ("16mm", "۱۶ میلی‌متر", null)
            }),
            new PresetAttribute("brushless", "موتور براشلس (بدون ذغال)", AttributeDataType.Boolean, null, true, false, false, 6, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("warranty_months", "مدت گارانتی", AttributeDataType.Number, "ماه", true, false, false, 7, Array.Empty<(string, string, string?)>())
        },
        Mappings: new[]
        {
            new PresetMapping("tools", "power_source", false, true, 1),
            new PresetMapping("tools", "warranty_months", false, true, 7),
            new PresetMapping("power-tools", "wattage", false, true, 2),
            new PresetMapping("power-tools", "voltage", false, true, 3),
            new PresetMapping("power-tools", "brushless", false, true, 6),
            new PresetMapping("drills", "torque_nm", false, true, 4),
            new PresetMapping("drills", "chuck_size_mm", false, true, 5)
        });

    private static CatalogPreset BuildElectronicsPreset() => new(
        Categories: new[]
        {
            new PresetCategory("electronics", "کالای دیجیتال", "electronics", null, 1),
            new PresetCategory("mobiles", "گوشی موبایل", "mobile-phones", "electronics", 1),
            new PresetCategory("laptops", "لپ‌تاپ و اولترابوک", "laptops", "electronics", 2),
            new PresetCategory("audio", "هدفون و اسپیکر", "audio-devices", "electronics", 3)
        },
        Attributes: new[]
        {
            new PresetAttribute("ram_gb", "حافظه رم", AttributeDataType.Select, "گیگابایت", true, true, false, 1, new (string, string, string?)[]
            {
                ("4gb", "۴ گیگابایت", null),
                ("8gb", "۸ گیگابایت", null),
                ("12gb", "۱۲ گیگابایت", null),
                ("16gb", "۱۶ گیگابایت", null),
                ("32gb", "۳۲ گیگابایت", null)
            }),
            new PresetAttribute("storage_gb", "حافظه داخلی", AttributeDataType.Select, "گیگابایت", true, true, false, 2, new (string, string, string?)[]
            {
                ("64gb", "۶۴ گیگابایت", null),
                ("128gb", "۱۲۸ گیگابایت", null),
                ("256gb", "۲۵۶ گیگابایت", null),
                ("512gb", "۵۱۲ گیگابایت", null),
                ("1tb", "۱ ترابایت", null)
            }),
            new PresetAttribute("screen_inch", "اندازه صفحه‌نمایش", AttributeDataType.Number, "اینچ", true, false, false, 3, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("battery_mah", "ظرفیت باتری", AttributeDataType.Number, "میلی‌آمپر", true, false, false, 4, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("supports_5g", "پشتیبانی از 5G", AttributeDataType.Boolean, null, true, false, false, 5, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("warranty_months", "مدت گارانتی", AttributeDataType.Number, "ماه", true, false, false, 6, Array.Empty<(string, string, string?)>())
        },
        Mappings: new[]
        {
            new PresetMapping("electronics", "warranty_months", false, true, 6),
            new PresetMapping("mobiles", "ram_gb", false, true, 1),
            new PresetMapping("mobiles", "storage_gb", false, true, 2),
            new PresetMapping("mobiles", "screen_inch", false, true, 3),
            new PresetMapping("mobiles", "battery_mah", false, true, 4),
            new PresetMapping("mobiles", "supports_5g", false, true, 5),
            new PresetMapping("laptops", "ram_gb", false, true, 1),
            new PresetMapping("laptops", "storage_gb", false, true, 2),
            new PresetMapping("laptops", "screen_inch", false, true, 3)
        });

    private static CatalogPreset BuildCosmeticsPreset() => new(
        Categories: new[]
        {
            new PresetCategory("cosmetics", "آرایشی و بهداشتی", "cosmetics", null, 1),
            new PresetCategory("skincare", "مراقبت از پوست", "skincare", "cosmetics", 1),
            new PresetCategory("makeup", "لوازم آرایشی", "makeup", "cosmetics", 2),
            new PresetCategory("perfume", "عطر و ادکلن", "perfumes", "cosmetics", 3)
        },
        Attributes: new[]
        {
            new PresetAttribute("skin_type", "نوع پوست مناسب", AttributeDataType.MultiSelect, null, true, false, true, 1, new (string, string, string?)[]
            {
                ("dry", "پوست خشک", null),
                ("oily", "پوست چرب", null),
                ("combination", "پوست مختلط", null),
                ("sensitive", "پوست حساس", null),
                ("all", "انواع پوست", null)
            }),
            new PresetAttribute("volume_ml", "حجم", AttributeDataType.Number, "میلی‌لیتر", true, true, false, 2, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("spf_level", "میزان SPF", AttributeDataType.Number, null, true, false, false, 3, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("paraben_free", "فاقد پارابن", AttributeDataType.Boolean, null, true, false, false, 4, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("origin_country", "کشور سازنده", AttributeDataType.Text, null, false, false, true, 5, Array.Empty<(string, string, string?)>())
        },
        Mappings: new[]
        {
            new PresetMapping("cosmetics", "volume_ml", false, true, 2),
            new PresetMapping("cosmetics", "paraben_free", false, true, 4),
            new PresetMapping("cosmetics", "origin_country", false, true, 5),
            new PresetMapping("skincare", "skin_type", false, true, 1),
            new PresetMapping("skincare", "spf_level", false, true, 3)
        });

    private static CatalogPreset BuildHomePreset() => new(
        Categories: new[]
        {
            new PresetCategory("home", "خانه و آشپزخانه", "home-kitchen", null, 1),
            new PresetCategory("cookware", "ظروف پخت‌وپز", "cookware", "home", 1),
            new PresetCategory("appliances", "لوازم برقی آشپزخانه", "kitchen-appliances", "home", 2),
            new PresetCategory("decor", "دکوراسیون و روشنایی", "home-decor", "home", 3)
        },
        Attributes: new[]
        {
            new PresetAttribute("body_material", "جنس بدنه", AttributeDataType.Select, null, true, false, true, 1, new (string, string, string?)[]
            {
                ("steel", "استیل ضدزنگ", null),
                ("granite", "گرانیت", null),
                ("ceramic", "سرامیک", null),
                ("wood", "چوب طبیعی", null),
                ("glass", "شیشه مقاوم", null)
            }),
            new PresetAttribute("dishwasher_safe", "قابل شست‌وشو در ماشین ظرفشویی", AttributeDataType.Boolean, null, true, false, false, 2, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("capacity_liters", "گنجایش", AttributeDataType.Number, "لیتر", true, false, false, 3, Array.Empty<(string, string, string?)>()),
            new PresetAttribute("wattage", "توان مصرفی", AttributeDataType.Number, "وات", true, false, false, 4, Array.Empty<(string, string, string?)>())
        },
        Mappings: new[]
        {
            new PresetMapping("home", "body_material", false, true, 1),
            new PresetMapping("cookware", "dishwasher_safe", false, true, 2),
            new PresetMapping("cookware", "capacity_liters", false, true, 3),
            new PresetMapping("appliances", "wattage", false, true, 4),
            new PresetMapping("appliances", "capacity_liters", false, true, 3)
        });

    #endregion
}