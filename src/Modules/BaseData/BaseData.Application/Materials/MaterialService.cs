using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Materials;
using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Materials;
using BaseData.Domain.Units;
using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using Platform.Kernel.Attachments;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Lists;
using Platform.Kernel.Metadata;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Quantities;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Materials;

/// <summary>
/// 物料用例（F-B03，BE-012 / BE-115）：按契约 §6 的记录数据读写，自定义字段值经内核 <see cref="ExtensionValues"/> 读写。
/// 保存前按表单 Schema 做服务端校验（内核 <see cref="FormSubmission"/>，BE-009）：未知字段、只读字段被修改、规则不满足都在这里拒绝。
/// 一个命令一个事务；列表查询走内核动态列表（BE-010）。
/// 编码按编码规则（<see cref="MaterialObject.Code"/>）生成或手工输入，分类段取物料分类的编码段；分类与计量单位必须存在，
/// 计量单位须启用，且物料被 BOM / 工艺路线 / 单据引用后不可改单位。
/// </summary>
public sealed class MaterialService(
    IMaterialRepository repository,
    IMaterialReferences usage,
    INumberingService numbering,
    IObjectFieldProvider fieldProvider,
    IFieldAccessProvider fieldAccess,
    IFormLayoutProvider formLayouts,
    IEnumerable<IReferenceDisplayResolver> referenceResolvers,
    IAttachmentService attachments,
    IDynamicListService listService,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    private const string CategoryKey = "category";

    public async Task<Result<RecordData>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token =>
            {
                var material = await repository.FindAsync(id, token).ConfigureAwait(false);
                return material is null ? AppError.NotFound() : await ToRecordAsync(material, fields, token).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 候选项（引用字段 <c>lookupUrl</c>，契约 §3.4）：只含启用的物料，标签为「编码 名称」；<c>attrs</c> 带出计量单位的精度与取舍规则
    /// （<c>scale</c>、<c>roundingRule</c>，供数量字段 <c>quantity.unitFrom</c> 即时舍入）、单位名称、物料属性与规格。
    /// </summary>
    public async Task<Result<LookupResponse>> LookupAsync(string? keyword, string? materialType, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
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

    /// <summary>列表查询：筛选、排序、分页全部交给内核动态列表（BE-010），按 <c>basedata.material</c> 的列表 Schema 校验。</summary>
    public Task<Result<ListQueryResponse>> QueryAsync(ListQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return listService.QueryAsync(MaterialObject.Code, request, cancellationToken);
    }

    public async Task<Result<RecordData>> CreateAsync(SaveRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var input = ReadInput(request, out var invalid);
        if (invalid is not null)
        {
            return invalid;
        }

        // 编码方式：手工输入时编码必填，缺失与其余字段错误一并报告；自动方式先校验其余输入再取号，输入有误不白占号
        var mode = await numbering.GetModeAsync(MaterialObject.Code, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        var layout = await formLayouts.ResolveAsync(MaterialObject.Code, cancellationToken).ConfigureAwait(false);
        var validated = FormSubmission.Validate(FormSchemaBuilder.Build(fields, FormMode.Create, layout), request.Values);
        if (validated.IsFailure)
        {
            var error = validated.Error;
            if (mode.Value == NumberingMode.Manual && string.IsNullOrWhiteSpace(input.Code) && error.Code == CommonErrors.ValidationFailed)
            {
                return AppError.Validation([FieldError.Validation(MaterialFields.Code, "validation.required"), .. error.FieldErrors]);
            }

            return error;
        }

        var ext = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
            ? ExtensionValues.Merge([], submittedExt, fields)
            : Result.Ok(new JsonObject());
        if (ext.IsFailure)
        {
            return ext.Error;
        }

        var extReferences = await ReferenceExistence.CheckAsync(referenceResolvers, fields, ext.Value, null, cancellationToken).ConfigureAwait(false);
        if (extReferences.IsFailure)
        {
            return extReferences.Error;
        }

        var extAttachments = await AttachmentFieldValues.CheckAsync(attachments, MaterialObject.Code, fields, ext.Value, null, cancellationToken).ConfigureAwait(false);
        if (extAttachments.IsFailure)
        {
            return extAttachments.Error;
        }

        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId!.Value; // RequireUser 已确认

        var references = await ResolveReferencesAsync(input, cancellationToken).ConfigureAwait(false);
        if (references.IsFailure)
        {
            return references.Error;
        }

        var code = input.Code;
        if (mode.Value != NumberingMode.Manual)
        {
            var dryRun = Material.Create("-", input.Name, input.Spec, input.CategoryId, input.MaterialType, input.UomId, input.Status, ext.Value, now, userId);
            if (dryRun.IsFailure)
            {
                return dryRun.Error;
            }

            var context = references.Value.Category is { } category
                ? new NumberingContext { Categories = new Dictionary<string, string>(StringComparer.Ordinal) { [CategoryKey] = category.EffectiveCodeSegment } }
                : null;
            var resolved = await numbering.ResolveCodeAsync(MaterialObject.Code, input.Code, context, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            code = resolved.Value;
        }

        var created = Material.Create(code, input.Name, input.Spec, input.CategoryId, input.MaterialType, input.UomId, input.Status, ext.Value, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var material = created.Value;
        try
        {
            var duplicated = await repository.ExecuteInTransactionAsync(
                async token =>
                {
                    if (await repository.CodeExistsAsync(material.Code, token).ConfigureAwait(false))
                    {
                        return true;
                    }

                    repository.Add(material);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return false;
                },
                cancellationToken).ConfigureAwait(false);

            if (duplicated)
            {
                return CodeDuplicated(material.Code);
            }
        }
        catch (MaterialCodeDuplicatedException)
        {
            // 并发新增同一编码：唯一索引兜底
            return CodeDuplicated(material.Code);
        }
        catch (MaterialRelationViolatedException)
        {
            return ReferenceInvalid(input);
        }

        return await ToRecordAsync(material, fields, references.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>修改：未提交的字段保持原值（契约 §6.2 要求前端提交全部字段，缺省不视为清空）；编码不可修改。</summary>
    public async Task<Result<RecordData>> UpdateAsync(Guid id, SaveRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var schema = FormSchemaBuilder.Build(fields, FormMode.Edit, await formLayouts.ResolveAsync(MaterialObject.Code, cancellationToken).ConfigureAwait(false));
        var input = ReadInput(request, out var invalid);
        if (invalid is not null)
        {
            return invalid;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } material)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    // 编码在编辑表单中只读：值与库中相同视为未修改、放行，不同则拒绝（契约 §6.2）；未提交的字段按原值校验
                    var current = await ToRecordAsync(material, fields, token).ConfigureAwait(false);
                    var validated = FormSubmission.Validate(schema, request.Values, current.Values);
                    if (validated.IsFailure)
                    {
                        return validated.Error;
                    }

                    var ext = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
                        ? ExtensionValues.Merge(material.Ext, submittedExt, fields)
                        : Result.Ok(material.Ext);
                    if (ext.IsFailure)
                    {
                        return ext.Error;
                    }

                    var extReferences = await ReferenceExistence.CheckAsync(referenceResolvers, fields, ext.Value, material.Ext, token).ConfigureAwait(false);
                    if (extReferences.IsFailure)
                    {
                        return extReferences.Error;
                    }

                    var extAttachments = await AttachmentFieldValues.CheckAsync(attachments, MaterialObject.Code, fields, ext.Value, material.Ext, token).ConfigureAwait(false);
                    if (extAttachments.IsFailure)
                    {
                        return extAttachments.Error;
                    }

                    // 未提交（或被字段权限隐藏）的字段保持原值；提交了 null 表示清空（仅分类 / 规格可空）
                    var has = request.Values;
                    var uomId = has.ContainsKey(MaterialFields.UomId) ? input.UomId : material.UomId;
                    var categoryId = has.ContainsKey(MaterialFields.CategoryId) ? input.CategoryId : material.CategoryId;

                    if (uomId != material.UomId
                        && await usage.IsReferencedAsync(material.Id, token).ConfigureAwait(false))
                    {
                        return new AppError(MaterialErrors.UnitLocked);
                    }

                    var resolved = await ResolveReferencesInTransactionAsync(categoryId, uomId, uomId != material.UomId, token).ConfigureAwait(false);
                    if (resolved.IsFailure)
                    {
                        return resolved.Error;
                    }

                    var updated = material.Update(
                        has.ContainsKey(MaterialFields.Name) ? input.Name : material.Name,
                        has.ContainsKey(MaterialFields.Spec) ? input.Spec : material.Spec,
                        categoryId,
                        has.ContainsKey(MaterialFields.MaterialType) ? input.MaterialType : material.MaterialType,
                        uomId,
                        has.ContainsKey(MaterialFields.Status) ? input.Status : material.Status,
                        ext.Value,
                        timeProvider.GetUtcNow(),
                        tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    repository.ExpectVersion(material, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(material, fields, resolved.Value, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (MaterialRelationViolatedException)
        {
            return ReferenceInvalid(input);
        }
    }

    /// <summary>删除。未被引用的基础资料可物理删除（docs/standards/06 §5）；被 BOM / 工艺路线 / 单据引用后不可删，可改为停用。</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        try
        {
            return await repository.ExecuteInTransactionAsync<Result>(
                async token =>
                {
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } material)
                    {
                        return AppError.NotFound();
                    }

                    if (await usage.IsReferencedAsync(material.Id, token).ConfigureAwait(false))
                    {
                        return CommonErrors.RecordReferenced;
                    }

                    repository.Remove(material);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            // 同时被他人删除
            return AppError.NotFound();
        }
    }

    /// <summary>引用的分类 / 计量单位必须存在；计量单位须启用（停用的单位不可选用）。读事务，在取号前完成。</summary>
    private Task<Result<ResolvedReferences>> ResolveReferencesAsync(MaterialInput input, CancellationToken cancellationToken) =>
        repository.ExecuteInTransactionAsync(
            token => ResolveReferencesInTransactionAsync(input.CategoryId, input.UomId, requireEnabledUnit: true, token),
            cancellationToken);

    private async Task<Result<ResolvedReferences>> ResolveReferencesInTransactionAsync(
        Guid? categoryId, Guid? uomId, bool requireEnabledUnit, CancellationToken cancellationToken)
    {
        MaterialCategory? category = null;
        if (categoryId is { } categoryKey)
        {
            category = await repository.FindCategoryAsync(categoryKey, cancellationToken).ConfigureAwait(false);
            if (category is null)
            {
                return AppError.Validation(FieldError.Validation(MaterialFields.CategoryId, "validation.reference_invalid"));
            }
        }

        Unit? unit = null;
        if (uomId is { } unitKey)
        {
            unit = await repository.FindUnitAsync(unitKey, cancellationToken).ConfigureAwait(false);
            if (unit is null)
            {
                return AppError.Validation(FieldError.Validation(MaterialFields.UomId, "validation.reference_invalid"));
            }

            if (requireEnabledUnit && !unit.IsEnabled)
            {
                return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = unit.Name });
            }
        }

        return new ResolvedReferences(category, unit);
    }

    private async Task<RecordData> ToRecordAsync(Material material, ObjectFieldSet fields, CancellationToken cancellationToken)
    {
        var category = material.CategoryId is { } categoryId ? await repository.FindCategoryAsync(categoryId, cancellationToken).ConfigureAwait(false) : null;
        var unit = await repository.FindUnitAsync(material.UomId, cancellationToken).ConfigureAwait(false);
        return await ToRecordAsync(material, fields, new ResolvedReferences(category, unit), cancellationToken).ConfigureAwait(false);
    }

    private async Task<RecordData> ToRecordAsync(Material material, ObjectFieldSet fields, ResolvedReferences references, CancellationToken cancellationToken)
    {
        var display = ToDisplay(fields, references) ?? [];
        foreach (var (key, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields, material.Ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = name;
        }

        foreach (var (key, names) in await AttachmentFieldValues.DisplayAsync(attachments, fields, material.Ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = names;
        }

        return new RecordData
        {
            Id = material.Id,
            Version = material.Version,
            Values = ToValues(material, fields),
            Display = display.Count == 0 ? null : display,
        };
    }

    /// <summary>引用字段的显示名（契约 §6.1 <c>display</c>），被字段权限隐藏的字段不返回。</summary>
    private static Dictionary<string, JsonElement>? ToDisplay(ObjectFieldSet fields, ResolvedReferences references)
    {
        var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        Add(MaterialFields.CategoryId, references.Category?.Name);
        Add(MaterialFields.UomId, references.Unit?.Name);
        return display.Count == 0 ? null : display;

        void Add(string key, string? name)
        {
            if (name is not null && fields.Fields.Any(field => field.Key == key))
            {
                display[key] = JsonSerializer.SerializeToElement(name);
            }
        }
    }

    /// <summary>记录值；字段清单里没有的预置字段（被字段权限隐藏）不返回。</summary>
    private static Dictionary<string, JsonElement> ToValues(Material material, ObjectFieldSet fields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        AddIfVisible(MaterialFields.Code, material.Code);
        AddIfVisible(MaterialFields.Name, material.Name);
        AddIfVisible(MaterialFields.Spec, material.Spec);
        AddIfVisible(MaterialFields.CategoryId, material.CategoryId);
        AddIfVisible(MaterialFields.MaterialType, material.MaterialType);
        AddIfVisible(MaterialFields.UomId, material.UomId);
        AddIfVisible(MaterialFields.Status, material.Status);
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(material.Ext, fields));
        return values;

        void AddIfVisible(string key, object? value)
        {
            if (fields.Fields.Any(field => field.Key == key))
            {
                values[key] = JsonSerializer.SerializeToElement(value);
            }
        }
    }

    /// <summary>预置字段：文本为字符串或 <c>null</c>，引用为 UUID 字符串或 <c>null</c>；缺省为 <c>null</c>。类型不符返回请求无效。</summary>
    private static MaterialInput ReadInput(SaveRecordRequest request, out AppError? invalid)
    {
        AppError? problem = null;
        var input = new MaterialInput(
            Text(MaterialFields.Code),
            Text(MaterialFields.Name),
            Text(MaterialFields.Spec),
            Reference(MaterialFields.CategoryId),
            Text(MaterialFields.MaterialType),
            Reference(MaterialFields.UomId),
            Text(MaterialFields.Status));
        invalid = problem;
        return input;

        string? Text(string key)
        {
            if (!request.Values.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }

            problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是字符串");
            return null;
        }

        Guid? Reference(string key) => Text(key) is { } text && Guid.TryParse(text, out var id) ? id : null;
    }

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError ReferenceInvalid(MaterialInput input) =>
        AppError.Validation(FieldError.Validation(input.CategoryId is null ? MaterialFields.UomId : MaterialFields.CategoryId, "validation.reference_invalid"));

    /// <summary>字段清单，已按当前用户的字段权限处理（F-K07）：隐藏的字段不返回、不接受；只读的字段不能改。</summary>
    private async Task<ObjectFieldSet> GetFieldsAsync(CancellationToken cancellationToken)
    {
        var fields = await fieldProvider.GetAsync(MaterialObject.Code, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {MaterialObject.Code} 未登记到元数据内核。");
        return fields.Apply(await fieldAccess.GetAsync(MaterialObject.Code, cancellationToken).ConfigureAwait(false));
    }

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    private sealed record MaterialInput(string? Code, string? Name, string? Spec, Guid? CategoryId, string? MaterialType, Guid? UomId, string? Status);

    private sealed record ResolvedReferences(MaterialCategory? Category, Unit? Unit);
}
