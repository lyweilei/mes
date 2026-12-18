using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Equipments;
using BaseData.Domain.Equipments;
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
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Equipments;

/// <summary>
/// 设备用例（F-B08，BE-305）：按契约 §6 的记录数据读写，自定义字段值经内核 <see cref="ExtensionValues"/> 读写，
/// 保存前按表单 Schema 做服务端校验；一个命令一个事务；列表查询与导出走内核动态列表。
/// 编码按编码规则（<see cref="EquipmentObject.Code"/>）生成或手工输入；设备类型须存在且启用（沿用原值不受停用影响）。
/// 本期设备只是档案，没有被其他业务引用，可直接删除。
/// </summary>
public sealed class EquipmentService(
    IEquipmentRepository repository,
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
    public async Task<Result<RecordData>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        return await repository.ExecuteInTransactionAsync<Result<RecordData>>(
            async token => await repository.FindAsync(id, token).ConfigureAwait(false) is { } item
                ? await ToRecordAsync(item, fields, token).ConfigureAwait(false)
                : AppError.NotFound(),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>列表查询：筛选、排序、分页全部交给内核动态列表，按 <c>basedata.equipment</c> 的列表 Schema 校验。</summary>
    public Task<Result<ListQueryResponse>> QueryAsync(ListQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return listService.QueryAsync(EquipmentObject.Code, request, cancellationToken);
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
        var mode = await numbering.GetModeAsync(EquipmentObject.Code, cancellationToken).ConfigureAwait(false);
        if (mode.IsFailure)
        {
            return mode.Error;
        }

        var layout = await formLayouts.ResolveAsync(EquipmentObject.Code, cancellationToken).ConfigureAwait(false);
        var validated = FormSubmission.Validate(FormSchemaBuilder.Build(fields, FormMode.Create, layout), request.Values);
        if (validated.IsFailure)
        {
            var error = validated.Error;
            if (mode.Value == NumberingMode.Manual && string.IsNullOrWhiteSpace(input.Code) && error.Code == CommonErrors.ValidationFailed)
            {
                return AppError.Validation([FieldError.Validation(EquipmentFields.Code, "validation.required"), .. error.FieldErrors]);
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

        var checkedExt = await CheckExtAsync(fields, ext.Value, null, cancellationToken).ConfigureAwait(false);
        if (checkedExt.IsFailure)
        {
            return checkedExt.Error;
        }

        var typeChecked = await repository.ExecuteInTransactionAsync(
            token => CheckTypeAsync(input.TypeId, requireEnabled: true, token), cancellationToken).ConfigureAwait(false);
        if (typeChecked.IsFailure)
        {
            return typeChecked.Error;
        }

        var now = timeProvider.GetUtcNow();
        var userId = tenantContext.UserId!.Value; // RequireUser 已确认

        var code = input.Code;
        if (mode.Value != NumberingMode.Manual)
        {
            var dryRun = Equipment.Create("-", input.Name, input.Model, input.TypeId, input.PurchaseDate, input.Supplier, input.Status, ext.Value, now, userId);
            if (dryRun.IsFailure)
            {
                return dryRun.Error;
            }

            var resolved = await numbering.ResolveCodeAsync(EquipmentObject.Code, input.Code, null, cancellationToken).ConfigureAwait(false);
            if (resolved.IsFailure)
            {
                return resolved.Error;
            }

            code = resolved.Value;
        }

        var created = Equipment.Create(code, input.Name, input.Model, input.TypeId, input.PurchaseDate, input.Supplier, input.Status, ext.Value, now, userId);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var item = created.Value;
        try
        {
            var duplicated = await repository.ExecuteInTransactionAsync(
                async token =>
                {
                    if (await repository.CodeExistsAsync(item.Code, token).ConfigureAwait(false))
                    {
                        return true;
                    }

                    repository.Add(item);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return false;
                },
                cancellationToken).ConfigureAwait(false);

            if (duplicated)
            {
                return CodeDuplicated(item.Code);
            }
        }
        catch (EquipmentCodeDuplicatedException)
        {
            // 并发新增同一编码：唯一索引兜底
            return CodeDuplicated(item.Code);
        }
        catch (EquipmentTypeMissingException)
        {
            return TypeInvalid();
        }

        return await repository.ExecuteInTransactionAsync(token => ToRecordAsync(item, fields, token), cancellationToken).ConfigureAwait(false);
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
        var schema = FormSchemaBuilder.Build(fields, FormMode.Edit, await formLayouts.ResolveAsync(EquipmentObject.Code, cancellationToken).ConfigureAwait(false));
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
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } item)
                    {
                        return AppError.NotFound();
                    }

                    if (request.Version is not { } version)
                    {
                        return AppError.Validation(FieldError.Validation("version", "validation.required"));
                    }

                    // 编码在编辑表单中只读：值与库中相同视为未修改、放行，不同则拒绝（契约 §6.2）；未提交的字段按原值校验
                    var current = await ToRecordAsync(item, fields, token).ConfigureAwait(false);
                    var validated = FormSubmission.Validate(schema, request.Values, current.Values);
                    if (validated.IsFailure)
                    {
                        return validated.Error;
                    }

                    var ext = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
                        ? ExtensionValues.Merge(item.Ext, submittedExt, fields)
                        : Result.Ok(item.Ext);
                    if (ext.IsFailure)
                    {
                        return ext.Error;
                    }

                    var checkedExt = await CheckExtAsync(fields, ext.Value, item.Ext, token).ConfigureAwait(false);
                    if (checkedExt.IsFailure)
                    {
                        return checkedExt.Error;
                    }

                    var has = request.Values;
                    var typeId = has.ContainsKey(EquipmentFields.TypeId) ? input.TypeId : item.TypeId;

                    // 类型未变时不要求启用：已选的设备类型被停用后，设备仍可照常修改其他字段
                    var typeChecked = await CheckTypeAsync(typeId, requireEnabled: typeId != item.TypeId, token).ConfigureAwait(false);
                    if (typeChecked.IsFailure)
                    {
                        return typeChecked.Error;
                    }

                    var updated = item.Update(
                        has.ContainsKey(EquipmentFields.Name) ? input.Name : item.Name,
                        has.ContainsKey(EquipmentFields.Model) ? input.Model : item.Model,
                        typeId,
                        has.ContainsKey(EquipmentFields.PurchaseDate) ? input.PurchaseDate : item.PurchaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        has.ContainsKey(EquipmentFields.Supplier) ? input.Supplier : item.Supplier,
                        has.ContainsKey(EquipmentFields.Status) ? input.Status : item.Status,
                        ext.Value,
                        timeProvider.GetUtcNow(),
                        tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    repository.ExpectVersion(item, version);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return await ToRecordAsync(item, fields, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
        catch (EquipmentTypeMissingException)
        {
            return TypeInvalid();
        }
    }

    /// <summary>删除。本期设备没有被其他业务引用，可物理删除（docs/standards/06 §5）；不再使用的设备建议改状态为「报废」。</summary>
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
                    if (await repository.FindAsync(id, token).ConfigureAwait(false) is not { } item)
                    {
                        return AppError.NotFound();
                    }

                    repository.Remove(item);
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

    /// <summary>设备类型必须存在；<paramref name="requireEnabled"/> 时还须启用（停用的类型不可新选）。在事务内调用。</summary>
    private async Task<Result> CheckTypeAsync(Guid? typeId, bool requireEnabled, CancellationToken cancellationToken)
    {
        if (typeId is not { } key)
        {
            return Result.Ok();
        }

        var type = await repository.FindTypeAsync(key, cancellationToken).ConfigureAwait(false);
        if (type is null)
        {
            return TypeInvalid();
        }

        if (requireEnabled && !type.IsEnabled)
        {
            return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = type.Name });
        }

        return Result.Ok();
    }

    private async Task<Result> CheckExtAsync(ObjectFieldSet fields, JsonObject ext, JsonObject? original, CancellationToken cancellationToken)
    {
        var references = await ReferenceExistence.CheckAsync(referenceResolvers, fields, ext, original, cancellationToken).ConfigureAwait(false);
        if (references.IsFailure)
        {
            return references.Error;
        }

        return await AttachmentFieldValues.CheckAsync(attachments, EquipmentObject.Code, fields, ext, original, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RecordData> ToRecordAsync(Equipment item, ObjectFieldSet fields, CancellationToken cancellationToken)
    {
        var display = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (item.TypeId is { } typeId
            && fields.Fields.Any(field => field.Key == EquipmentFields.TypeId)
            && await repository.FindTypeAsync(typeId, cancellationToken).ConfigureAwait(false) is { } type)
        {
            display[EquipmentFields.TypeId] = JsonSerializer.SerializeToElement($"{type.Code} {type.Name}");
        }

        foreach (var (key, name) in await ReferenceExistence.DisplayAsync(referenceResolvers, fields, item.Ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = name;
        }

        foreach (var (key, names) in await AttachmentFieldValues.DisplayAsync(attachments, fields, item.Ext, cancellationToken).ConfigureAwait(false))
        {
            display[key] = names;
        }

        return new RecordData
        {
            Id = item.Id,
            Version = item.Version,
            Values = ToValues(item, fields),
            Display = display.Count == 0 ? null : display,
        };
    }

    /// <summary>记录值；字段清单里没有的预置字段（被字段权限隐藏）不返回。</summary>
    private static Dictionary<string, JsonElement> ToValues(Equipment item, ObjectFieldSet fields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        AddIfVisible(EquipmentFields.Code, item.Code);
        AddIfVisible(EquipmentFields.Name, item.Name);
        AddIfVisible(EquipmentFields.Model, item.Model);
        AddIfVisible(EquipmentFields.TypeId, item.TypeId);
        AddIfVisible(EquipmentFields.PurchaseDate, item.PurchaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        AddIfVisible(EquipmentFields.Supplier, item.Supplier);
        AddIfVisible(EquipmentFields.Status, item.Status);
        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(item.Ext, fields));
        return values;

        void AddIfVisible(string key, object? value)
        {
            if (fields.Fields.Any(field => field.Key == key))
            {
                values[key] = JsonSerializer.SerializeToElement(value);
            }
        }
    }

    /// <summary>预置字段：文本（含日期 <c>yyyy-MM-dd</c>）为字符串或 <c>null</c>，引用为 UUID 字符串或 <c>null</c>；缺省为 <c>null</c>。类型不符返回请求无效。</summary>
    private static EquipmentInput ReadInput(SaveRecordRequest request, out AppError? invalid)
    {
        AppError? problem = null;
        var input = new EquipmentInput(
            Text(EquipmentFields.Code),
            Text(EquipmentFields.Name),
            Text(EquipmentFields.Model),
            Reference(EquipmentFields.TypeId),
            Text(EquipmentFields.PurchaseDate),
            Text(EquipmentFields.Supplier),
            Text(EquipmentFields.Status));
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

        Guid? Reference(string key)
        {
            var text = Text(key);
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (Guid.TryParse(text, out var id))
            {
                return id;
            }

            problem ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是 UUID");
            return null;
        }
    }

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private static AppError TypeInvalid() => AppError.Validation(FieldError.Validation(EquipmentFields.TypeId, "validation.reference_invalid"));

    /// <summary>字段清单，已按当前用户的字段权限处理（F-K07）：隐藏的字段不返回、不接受；只读的字段不能改。</summary>
    private async Task<ObjectFieldSet> GetFieldsAsync(CancellationToken cancellationToken)
    {
        var fields = await fieldProvider.GetAsync(EquipmentObject.Code, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"业务对象 {EquipmentObject.Code} 未登记到元数据内核。");
        return fields.Apply(await fieldAccess.GetAsync(EquipmentObject.Code, cancellationToken).ConfigureAwait(false));
    }

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);

    private sealed record EquipmentInput(string? Code, string? Name, string? Model, Guid? TypeId, string? PurchaseDate, string? Supplier, string? Status);
}
