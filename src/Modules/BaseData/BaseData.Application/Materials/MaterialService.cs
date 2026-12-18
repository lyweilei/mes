using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Materials;
using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Materials;
using BaseData.Domain.Units;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.Numbering;
using Platform.Kernel.Quantities;
using Platform.Kernel.Records;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Materials;

/// <summary>
/// 物料用例（F-B03，BE-012 / BE-115）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明物料自己的差异：字段映射；编码规则的分类段取物料分类的编码段；分类与计量单位必须存在，计量单位须启用，
/// 且物料被 BOM / 工艺路线 / 单据引用后不可改单位；删除前判定引用；候选项（<see cref="LookupAsync"/>）带出单位精度与取舍规则。
/// </summary>
public sealed class MaterialService(IMaterialRepository repository, IMaterialReferences usage, RecordServiceDependencies dependencies)
    : RecordService<Material>(repository, dependencies)
{
    private const string CategoryKey = "category";

    protected override string ObjectCode => MaterialObject.Code;

    protected override IReadOnlyList<RecordInputField> InputFields { get; } =
    [
        new(MaterialFields.Code),
        new(MaterialFields.Name),
        new(MaterialFields.Spec),
        new(MaterialFields.CategoryId, RecordInputKind.Reference),
        new(MaterialFields.MaterialType),
        new(MaterialFields.UomId, RecordInputKind.Reference),
        new(MaterialFields.Status),
    ];

    protected override RecordAccessors<Material> Accessors { get; } = new(item => item.Id, item => item.Code, item => item.Version, item => item.Ext);

    protected override bool ChecksReferences => true;

    /// <summary>候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）：只含启用的物料，标签为「编码 名称」；<c>attrs</c> 带出计量单位的精度与取舍规则
    /// （<c>scale</c>、<c>roundingRule</c>，供数量字段 <c>quantity.unitFrom</c> 即时舍入）、单位名称、物料属性与规格。</summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, string? materialType, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (!string.IsNullOrWhiteSpace(materialType) && !MaterialTypes.All.Contains(materialType))
        {
            return AppError.Validation(FieldError.Validation("materialType", "validation.option_invalid"));
        }

        var (currentPage, size) = Paging.Normalize(page, pageSize);
        return await repository.ExecuteInTransactionAsync<Result<LookupResponse>>(
            async token =>
            {
                var (items, total) = await repository.LookupAsync(keyword, materialType, currentPage, size, token).ConfigureAwait(false);
                var units = await repository.FindUnitsAsync([.. items.Select(material => material.UomId).Distinct()], token).ConfigureAwait(false);
                return new LookupResponse
                {
                    Items =
                    [
                        .. items.Select(material => new LookupItem
                        {
                            Id = material.Id,
                            Label = $"{material.Code} {material.Name}",
                            Attrs = LookupAttrs(material, units.GetValueOrDefault(material.UomId)),
                        }),
                    ],
                    Total = total,
                    Page = currentPage,
                    PageSize = size,
                };
            },
            cancellationToken).ConfigureAwait(false);
    }

    protected override Result<Material> CreateEntity(RecordValues input, string? code, JsonObject ext, DateTimeOffset now, Guid userId) =>
        Material.Create(
            code,
            input.Text(MaterialFields.Name),
            input.Text(MaterialFields.Spec),
            input.Reference(MaterialFields.CategoryId),
            input.Text(MaterialFields.MaterialType),
            input.Reference(MaterialFields.UomId),
            input.Text(MaterialFields.Status),
            ext,
            now,
            userId);

    protected override Result UpdateEntity(Material item, RecordValues input, JsonObject ext, DateTimeOffset now, Guid userId) =>
        item.Update(
            input.Has(MaterialFields.Name) ? input.Text(MaterialFields.Name) : item.Name,
            input.Has(MaterialFields.Spec) ? input.Text(MaterialFields.Spec) : item.Spec,
            CategoryIdOf(input, item),
            input.Has(MaterialFields.MaterialType) ? input.Text(MaterialFields.MaterialType) : item.MaterialType,
            UomIdOf(input, item),
            input.Has(MaterialFields.Status) ? input.Text(MaterialFields.Status) : item.Status,
            ext,
            now,
            userId);

    protected override void WriteValues(Material item, RecordValueWriter writer)
    {
        writer.Add(MaterialFields.Code, item.Code);
        writer.Add(MaterialFields.Name, item.Name);
        writer.Add(MaterialFields.Spec, item.Spec);
        writer.Add(MaterialFields.CategoryId, item.CategoryId);
        writer.Add(MaterialFields.MaterialType, item.MaterialType);
        writer.Add(MaterialFields.UomId, item.UomId);
        writer.Add(MaterialFields.Status, item.Status);
    }

    /// <summary>编码规则的分类段取所选物料分类的编码段；分类不存在时不带上下文（引用检查已先行拒绝）。</summary>
    protected override async Task<NumberingContext?> BuildNumberingContextAsync(RecordValues input, CancellationToken cancellationToken)
    {
        if (input.Reference(MaterialFields.CategoryId) is not { } categoryId)
        {
            return null;
        }

        var category = await repository.ExecuteInTransactionAsync(token => repository.FindCategoryAsync(categoryId, token), cancellationToken).ConfigureAwait(false);
        return category is null
            ? null
            : new NumberingContext { Categories = new Dictionary<string, string>(StringComparer.Ordinal) { [CategoryKey] = category.EffectiveCodeSegment } };
    }

    /// <summary>
    /// 分类 / 计量单位必须存在；计量单位须启用（停用的单位不可选用；修改时单位未变不要求启用）。
    /// 修改时物料已被 BOM / 工艺路线 / 单据引用则不可改计量单位。
    /// </summary>
    protected override async Task<Result> CheckReferencesAsync(RecordValues input, Material? existing, CancellationToken cancellationToken)
    {
        var categoryId = existing is null ? input.Reference(MaterialFields.CategoryId) : CategoryIdOf(input, existing);
        var uomId = existing is null ? input.Reference(MaterialFields.UomId) : UomIdOf(input, existing);
        var uomChanged = existing is null || uomId != existing.UomId;

        if (existing is not null && uomChanged
            && await usage.IsReferencedAsync(existing.Id, cancellationToken).ConfigureAwait(false))
        {
            return new AppError(MaterialErrors.UnitLocked);
        }

        if (categoryId is { } categoryKey && await repository.FindCategoryAsync(categoryKey, cancellationToken).ConfigureAwait(false) is null)
        {
            return AppError.Validation(FieldError.Validation(MaterialFields.CategoryId, "validation.reference_invalid"));
        }

        if (uomId is { } unitKey)
        {
            if (await repository.FindUnitAsync(unitKey, cancellationToken).ConfigureAwait(false) is not { } unit)
            {
                return AppError.Validation(FieldError.Validation(MaterialFields.UomId, "validation.reference_invalid"));
            }

            if (uomChanged && !unit.IsEnabled)
            {
                return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = unit.Name });
            }
        }

        return Result.Ok();
    }

    /// <summary>被 BOM / 工艺路线 / 单据引用后不可删，可改为停用。</summary>
    protected override async Task<Result> CheckDeletableAsync(Material item, CancellationToken cancellationToken) =>
        await usage.IsReferencedAsync(item.Id, cancellationToken).ConfigureAwait(false) ? CommonErrors.RecordReferenced : Result.Ok();

    protected override async Task AddDisplayAsync(Material item, ObjectFieldSet fields, IDictionary<string, JsonElement> display, CancellationToken cancellationToken)
    {
        if (item.CategoryId is { } categoryId
            && fields.Fields.Any(field => field.Key == MaterialFields.CategoryId)
            && await repository.FindCategoryAsync(categoryId, cancellationToken).ConfigureAwait(false) is { } category)
        {
            display[MaterialFields.CategoryId] = JsonSerializer.SerializeToElement(category.Name);
        }

        if (fields.Fields.Any(field => field.Key == MaterialFields.UomId)
            && await repository.FindUnitAsync(item.UomId, cancellationToken).ConfigureAwait(false) is { } unit)
        {
            display[MaterialFields.UomId] = JsonSerializer.SerializeToElement(unit.Name);
        }
    }

    /// <summary>所选分类或单位在校验之后被并发删除：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) =>
        exception is MaterialRelationViolatedException
            ? AppError.Validation(FieldError.Validation(MaterialFields.CategoryId, "validation.reference_invalid"))
            : null;

    private static Guid? CategoryIdOf(RecordValues input, Material item) => input.Has(MaterialFields.CategoryId) ? input.Reference(MaterialFields.CategoryId) : item.CategoryId;

    private static Guid UomIdOf(RecordValues input, Material item) => input.Has(MaterialFields.UomId) ? input.Reference(MaterialFields.UomId) ?? item.UomId : item.UomId;

    private static Dictionary<string, JsonElement> LookupAttrs(Material material, Unit? unit)
    {
        var attrs = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            ["materialType"] = JsonSerializer.SerializeToElement(material.MaterialType),
            ["spec"] = JsonSerializer.SerializeToElement(material.Spec),
        };
        if (unit is not null)
        {
            attrs["uomName"] = JsonSerializer.SerializeToElement(unit.Name);
            attrs["scale"] = JsonSerializer.SerializeToElement(unit.Scale);
            attrs["roundingRule"] = JsonSerializer.SerializeToElement(QuantityRounding.ToWire(unit.Rounding));
        }

        return attrs;
    }
}
