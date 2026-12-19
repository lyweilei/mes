using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Materials;
using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Materials;
using BaseData.Domain.Routings;
using BaseData.Domain.Units;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.Numbering;
using Platform.Kernel.Quantities;
using Platform.Kernel.Records;
using Platform.Kernel.Schemas;
using Platform.Kernel.Workflow;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Materials;

/// <summary>
/// 物料用例（F-B03，BE-012 / BE-115）：读写、校验、编码、并发、列表查询等通用流程由内核 <see cref="RecordService{TEntity}"/> 提供，
/// 本类只声明物料自己的差异：字段映射；编码规则的分类段取物料分类的编码段；分类与计量单位必须存在，计量单位须启用，
/// 且物料被 BOM / 工艺路线 / 单据引用后不可改单位；删除前判定引用；候选项（<see cref="LookupAsync"/>）带出单位精度与取舍规则。
/// </summary>
public sealed class MaterialService(IMaterialRepository repository, IMaterialReferences usage, IStateMachineService stateMachine, RecordServiceDependencies dependencies)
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
        new(MaterialFields.DefaultRoutingId, RecordInputKind.Reference),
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
            input.Reference(MaterialFields.DefaultRoutingId),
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
            DefaultRoutingIdOf(input, item),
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
        writer.Add(MaterialFields.DefaultRoutingId, item.DefaultRoutingId);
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

        return await CheckDefaultRoutingAsync(input, existing, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 默认工艺路线（F-B03 / F-B05）：只有自制件可设；新选用的路线必须存在且已生效（路线之后失效，已有引用不受影响，也不阻止其他字段修改）。
    /// </summary>
    private async Task<Result> CheckDefaultRoutingAsync(RecordValues input, Material? existing, CancellationToken cancellationToken)
    {
        var routingId = existing is null ? input.Reference(MaterialFields.DefaultRoutingId) : DefaultRoutingIdOf(input, existing);
        if (routingId is not { } key)
        {
            return Result.Ok();
        }

        var materialType = existing is null ? input.Text(MaterialFields.MaterialType) : input.Has(MaterialFields.MaterialType) ? input.Text(MaterialFields.MaterialType) : existing.MaterialType;
        if (!string.IsNullOrWhiteSpace(materialType) && materialType != MaterialTypes.SelfMade)
        {
            return new AppError(MaterialErrors.DefaultRoutingNotAllowed);
        }

        if (existing is not null && existing.DefaultRoutingId == key)
        {
            return Result.Ok();
        }

        if (await repository.FindRoutingAsync(key, cancellationToken).ConfigureAwait(false) is not { } routing)
        {
            return AppError.Validation(FieldError.Validation(MaterialFields.DefaultRoutingId, "validation.reference_invalid"));
        }

        return routing.Status == RoutingStatuses.Active
            ? Result.Ok()
            : new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = routing.Code });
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

        if (item.DefaultRoutingId is { } routingId
            && fields.Fields.Any(field => field.Key == MaterialFields.DefaultRoutingId)
            && await repository.FindRoutingAsync(routingId, cancellationToken).ConfigureAwait(false) is { } routing)
        {
            display[MaterialFields.DefaultRoutingId] = JsonSerializer.SerializeToElement($"{routing.Code} {routing.Name}");
        }
    }

    /// <summary>当前用户在指定状态下可执行的动作（列表页按行状态取，不依赖具体记录；状态未知返回空列表）。</summary>
    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsByStatusAsync(string? status, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        if (string.IsNullOrWhiteSpace(status))
        {
            return AppError.Validation(FieldError.Validation("status", "validation.required"));
        }

        return await stateMachine.GetAvailableActionsAsync(MaterialObject.Code, status, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>当前用户在该物料当前状态下可执行的动作（详情页按钮据此显示）。</summary>
    public async Task<Result<IReadOnlyList<AvailableAction>>> GetActionsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!Dependencies.TenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var status = await repository.ExecuteInTransactionAsync(async token => (await repository.FindAsync(id, token).ConfigureAwait(false))?.Status, cancellationToken).ConfigureAwait(false);
        return status is null ? AppError.NotFound() : await stateMachine.GetAvailableActionsAsync(MaterialObject.Code, status, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 状态流转（启用 / 停用，ADR 0092）：状态与权限由内核状态机判定，成功后写入新状态并把流转写入操作日志（同一事务）。
    /// 需要带回 <paramref name="version"/>，并发流转时后到者得到并发冲突。
    /// </summary>
    public async Task<Result<RecordData>> FireAsync(Guid id, string action, long version, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } item)
                    {
                        return AppError.NotFound();
                    }

                    var fired = await stateMachine.FireAsync(MaterialObject.Code, item.Id, item.Status, action, item, token).ConfigureAwait(false);
                    if (fired.IsFailure)
                    {
                        return fired.Error;
                    }

                    item.SetStatus(fired.Value.To, Dependencies.Time.GetUtcNow(), Dependencies.TenantContext.UserId!.Value); // RequireUser 已确认
                    repository.ExpectVersion(item, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(item, fields, token).ConfigureAwait(false);
                },
                result => result.IsSuccess,
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>所选分类、单位或默认工艺路线在校验之后被并发删除：外键兜底。</summary>
    protected override AppError? TranslateSaveFailure(Exception exception) =>
        exception is MaterialRelationViolatedException
            ? AppError.Validation(FieldError.Validation(MaterialFields.CategoryId, "validation.reference_invalid"))
            : null;

    private static Guid? CategoryIdOf(RecordValues input, Material item) => input.Has(MaterialFields.CategoryId) ? input.Reference(MaterialFields.CategoryId) : item.CategoryId;

    private static Guid? DefaultRoutingIdOf(RecordValues input, Material item) =>
        input.Has(MaterialFields.DefaultRoutingId) ? input.Reference(MaterialFields.DefaultRoutingId) : item.DefaultRoutingId;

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
