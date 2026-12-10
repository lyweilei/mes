using System.Text.Json;
using System.Text.Json.Nodes;
using BaseData.Contracts.Materials;
using BaseData.Domain.Materials;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace BaseData.Application.Materials;

/// <summary>
/// 物料用例（F-B03 简化版，BE-012）：按契约 §6 的记录数据读写，自定义字段值经内核 <see cref="ExtensionValues"/> 读写。
/// 一个命令一个事务；列表查询走内核动态列表（BE-010）。
/// </summary>
public sealed class MaterialService(
    IMaterialRepository repository,
    IObjectFieldProvider fieldProvider,
    IDynamicListService listService,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    private static readonly HashSet<string> _knownKeys =
        new([MaterialFields.Code, MaterialFields.Name, MaterialFields.UnitName, ExtensionValues.ValuesKey], StringComparer.Ordinal);

    public async Task<Result<RecordData>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved)
        {
            return AuthErrors.SessionExpired;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var material = await repository.ExecuteInTransactionAsync(token => repository.FindAsync(id, token), cancellationToken).ConfigureAwait(false);
        return material is null ? AppError.NotFound() : ToRecord(material, fields);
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

        if (CheckKeys(request) is { } unknown)
        {
            return unknown;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var text = ReadTexts(request, out var invalid);
        if (invalid is not null)
        {
            return invalid;
        }

        var ext = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
            ? ExtensionValues.Merge([], submittedExt, fields)
            : Result.Ok(new JsonObject());
        if (ext.IsFailure)
        {
            return ext.Error;
        }

        var created = Material.Create(
            text[MaterialFields.Code], text[MaterialFields.Name], text[MaterialFields.UnitName], ext.Value, timeProvider.GetUtcNow(), tenantContext.UserId!.Value); // RequireUser 已确认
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

        return ToRecord(material, fields);
    }

    /// <summary>修改：未提交的字段保持原值（契约 §6.2 要求前端提交全部字段，缺省不视为清空）；编码不可修改。</summary>
    public async Task<Result<RecordData>> UpdateAsync(Guid id, SaveRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RequireUser() is { } unauthorized)
        {
            return unauthorized;
        }

        if (CheckKeys(request) is { } unknown)
        {
            return unknown;
        }

        var fields = await GetFieldsAsync(cancellationToken).ConfigureAwait(false);
        var text = ReadTexts(request, out var invalid);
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

                    // 只读字段：值与库中相同视为未修改、放行；不同则拒绝（契约 §6.2）
                    if (request.Values.ContainsKey(MaterialFields.Code) && !string.Equals(text[MaterialFields.Code], material.Code, StringComparison.Ordinal))
                    {
                        return ExtensionValues.FieldReadonly(MaterialFields.Code);
                    }

                    var ext = request.Values.TryGetValue(ExtensionValues.ValuesKey, out var submittedExt)
                        ? ExtensionValues.Merge(material.Ext, submittedExt, fields)
                        : Result.Ok(material.Ext);
                    if (ext.IsFailure)
                    {
                        return ext.Error;
                    }

                    var updated = material.Update(
                        request.Values.ContainsKey(MaterialFields.Name) ? text[MaterialFields.Name] : material.Name,
                        request.Values.ContainsKey(MaterialFields.UnitName) ? text[MaterialFields.UnitName] : material.UnitName,
                        ext.Value,
                        timeProvider.GetUtcNow(),
                        tenantContext.UserId!.Value); // RequireUser 已确认
                    if (updated.IsFailure)
                    {
                        return updated.Error;
                    }

                    repository.ExpectVersion(material, checked((uint)version));
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return ToRecord(material, fields);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is MaterialConcurrencyException or OverflowException)
        {
            return CommonErrors.ConcurrencyConflict;
        }
    }

    /// <summary>删除。未被引用的基础资料可物理删除（docs/standards/06 §5）；Phase 0 尚无引用方。</summary>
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

                    repository.Remove(material);
                    await repository.SaveChangesAsync(token).ConfigureAwait(false);
                    return Result.Ok();
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (MaterialConcurrencyException)
        {
            // 同时被他人删除
            return AppError.NotFound();
        }
    }

    private static RecordData ToRecord(Material material, ObjectFieldSet fields) => new()
    {
        Id = material.Id,
        Version = material.Version,
        Values = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [MaterialFields.Code] = JsonSerializer.SerializeToElement(material.Code),
            [MaterialFields.Name] = JsonSerializer.SerializeToElement(material.Name),
            [MaterialFields.UnitName] = JsonSerializer.SerializeToElement(material.UnitName),
            [ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(material.Ext, fields)),
        },
    };

    /// <summary>不认识的字段返回 <c>perm.field.readonly</c>，不静默忽略（契约 §6.2）。</summary>
    private static AppError? CheckKeys(SaveRecordRequest request) =>
        request.Values.Keys.FirstOrDefault(key => !_knownKeys.Contains(key)) is { } unknown ? ExtensionValues.FieldReadonly(unknown) : null;

    /// <summary>预置文本字段：字符串或 <c>null</c>；缺省为 <c>null</c>。</summary>
    private static Dictionary<string, string?> ReadTexts(SaveRecordRequest request, out AppError? invalid)
    {
        invalid = null;
        var texts = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in new[] { MaterialFields.Code, MaterialFields.Name, MaterialFields.UnitName })
        {
            if (!request.Values.TryGetValue(key, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                texts[key] = null;
            }
            else if (value.ValueKind == JsonValueKind.String)
            {
                texts[key] = value.GetString();
            }
            else
            {
                invalid ??= new AppError(CommonErrors.RequestInvalid, detail: $"{key} 必须是字符串");
            }
        }

        return texts;
    }

    private static AppError CodeDuplicated(string code) =>
        new(CommonErrors.CodeDuplicated, new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code });

    private async Task<ObjectFieldSet> GetFieldsAsync(CancellationToken cancellationToken) =>
        await fieldProvider.GetAsync(MaterialObject.Code, cancellationToken).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"业务对象 {MaterialObject.Code} 未登记到元数据内核。");

    private AppError? RequireUser() =>
        tenantContext.IsResolved && tenantContext.UserId is not null ? null : new AppError(AuthErrors.SessionExpired);
}
