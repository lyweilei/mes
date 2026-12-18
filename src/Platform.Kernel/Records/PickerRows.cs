using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Records;

/// <summary>选择器子表一行引用的目标：显示文本、用于「已停用」提示的名称、是否启用。</summary>
public sealed record PickerTarget(string Label, string Name, bool IsEnabled);

/// <summary>读出的子表行草稿（尚未校验）。</summary>
public sealed record PickerRowDraft(int Index, Guid? Id, Guid TargetId, JsonObject Ext);

/// <summary>
/// 「选择器子表」（契约 §4.4）的通用处理：一列引用目标 + 行级自定义字段，行按 <c>id</c> 对比（新增 / 修改 / 删除），同一目标不能重复，
/// 新选用的目标须存在且启用（已有行保留后来被停用的目标）。与 <see cref="RecordService{TEntity}"/> 的子表接缝配合使用。
/// </summary>
/// <typeparam name="TRow">子表行实体。</typeparam>
/// <param name="Key">子表在表单里的键。</param>
/// <param name="TargetField">行里引用目标的列键。</param>
/// <param name="ObjectCode">行的业务对象代码（自定义字段、附件按它登记）。</param>
/// <param name="RowId">取行主键。</param>
/// <param name="RowTarget">取行引用的目标 ID。</param>
/// <param name="RowExt">取行的自定义字段值。</param>
/// <param name="Change">修改行的目标与自定义字段。</param>
public sealed record PickerRows<TRow>(
    string Key,
    string TargetField,
    string ObjectCode,
    Func<TRow, Guid> RowId,
    Func<TRow, Guid> RowTarget,
    Func<TRow, JsonObject> RowExt,
    Action<TRow, Guid, JsonObject> Change)
{
    /// <summary>请求里是否提交了该子表（未提交视为未修改）。</summary>
    public bool IsSubmitted(IReadOnlyDictionary<string, JsonElement> values) =>
        values.TryGetValue(Key, out var value) && value.ValueKind != JsonValueKind.Null;

    /// <summary>读出提交的子表行：解析目标 ID，行的 <c>ext</c> 与既有行合并并检查引用 / 附件；未提交返回空。</summary>
    public async Task<Result<IReadOnlyList<PickerRowDraft>>> ReadAsync(
        RecordServiceDependencies dependencies, IReadOnlyDictionary<string, JsonElement> values, IEnumerable<TRow> existing, ObjectFieldSet rowFields, CancellationToken cancellationToken)
    {
        if (!IsSubmitted(values))
        {
            return Result.Ok<IReadOnlyList<PickerRowDraft>>([]);
        }

        var byId = existing.ToDictionary(RowId);
        var rows = DetailRows.Read(values[Key]) ?? throw new InvalidOperationException("子表行的形态应已由表单校验保证。");
        var drafts = new List<PickerRowDraft>(rows.Count);
        for (var index = 0; index < rows.Count; index++)
        {
            var (id, row) = rows[index];
            TRow? original = byId.TryGetValue(id ?? Guid.Empty, out var found) ? found : default;
            var hasOriginal = id is not null && byId.ContainsKey(id.Value);

            var storedExt = hasOriginal ? RowExt(original!) : [];
            var ext = row.TryGetProperty(ExtensionValues.ValuesKey, out var submittedExt)
                ? ExtensionValues.Merge(storedExt, submittedExt, rowFields)
                : Result.Ok(storedExt);
            if (ext.IsFailure)
            {
                return ext.Error;
            }

            var references = await ReferenceExistence.CheckAsync(dependencies.ReferenceResolvers, rowFields, ext.Value, hasOriginal ? RowExt(original!) : null, cancellationToken).ConfigureAwait(false);
            if (references.IsFailure)
            {
                return references.Error;
            }

            var attachments = await AttachmentFieldValues.CheckAsync(dependencies.Attachments, ObjectCode, rowFields, ext.Value, hasOriginal ? RowExt(original!) : null, cancellationToken).ConfigureAwait(false);
            if (attachments.IsFailure)
            {
                return attachments.Error;
            }

            var target = row.TryGetProperty(TargetField, out var value) && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var parsed)
                ? parsed
                : hasOriginal ? RowTarget(original!) : Guid.Empty;
            drafts.Add(new PickerRowDraft(index, id, target, ext.Value));
        }

        return drafts;
    }

    /// <summary>业务校验：目标须存在、同一目标不重复、新选用 / 改选的目标须启用。读事务内调用。<paramref name="found"/> 返回存在的目标。</summary>
    public Result Validate(IReadOnlyList<PickerRowDraft> drafts, IReadOnlyDictionary<Guid, Guid> current, IReadOnlyDictionary<Guid, PickerTarget> found)
    {
        var seen = new HashSet<Guid>();
        foreach (var draft in drafts)
        {
            var path = $"{Key}[{draft.Index}].{TargetField}";
            if (draft.TargetId == Guid.Empty || !found.TryGetValue(draft.TargetId, out var target))
            {
                return AppError.Validation(FieldError.Validation(path, "validation.reference_invalid"));
            }

            if (!seen.Add(draft.TargetId))
            {
                return AppError.Validation(FieldError.Validation(path, "validation.duplicated"));
            }

            var unchanged = draft.Id is { } rowId && current.TryGetValue(rowId, out var original) && original == draft.TargetId;
            if (!target.IsEnabled && !unchanged)
            {
                return new AppError(CommonErrors.RecordDisabled, new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = target.Name });
            }
        }

        return Result.Ok();
    }

    /// <summary>校验用：该子表既有行的「行 ID → 目标 ID」。</summary>
    public Dictionary<Guid, Guid> Current(IEnumerable<TRow> existing) => existing.ToDictionary(RowId, RowTarget);

    /// <summary>按 <c>id</c> 对比后应用：删除未提交的行，修改保留的行，新增没有 <c>id</c> 的行。</summary>
    public void Apply(IReadOnlyList<PickerRowDraft> drafts, IReadOnlyList<TRow> existing, Func<Guid, JsonObject, TRow> create, Action<TRow> add, Action<TRow> remove)
    {
        var keep = drafts.Where(draft => draft.Id is not null).Select(draft => draft.Id!.Value).ToHashSet();
        foreach (var removed in existing.Where(row => !keep.Contains(RowId(row))))
        {
            remove(removed);
        }

        var byId = existing.ToDictionary(RowId);
        foreach (var draft in drafts)
        {
            if (draft.Id is { } rowId && byId.TryGetValue(rowId, out var row))
            {
                Change(row, draft.TargetId, draft.Ext);
            }
            else
            {
                add(create(draft.TargetId, draft.Ext));
            }
        }
    }

    /// <summary>行值（目标列 + 自定义字段，被字段权限隐藏的列不返回）。</summary>
    public Dictionary<string, JsonElement> Values(TRow row, ObjectFieldSet rowFields)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (rowFields.Fields.Any(field => field.Key == TargetField))
        {
            values[TargetField] = JsonSerializer.SerializeToElement(RowTarget(row));
        }

        values[ExtensionValues.ValuesKey] = JsonSerializer.SerializeToElement(ExtensionValues.Visible(RowExt(row), rowFields));
        return values;
    }

    /// <summary>编辑校验用的原行值（<see cref="FormSubmission.Validate"/> 的 <c>previousDetails</c>）。</summary>
    public IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>> Previous(IEnumerable<TRow> rows, ObjectFieldSet rowFields) =>
        [.. rows.OrderBy(RowId).Select(row => new KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>(RowId(row), Values(row, rowFields)))];

    /// <summary>
    /// 输出子表的行值，并填充行的显示名（<c>detailDisplay</c>）与 <c>isEnabled</c>（<c>detailAttrs</c>，前端据此标注「已停用」）。
    /// </summary>
    public async Task WriteAsync(
        RecordServiceDependencies dependencies, IEnumerable<TRow> rows, ObjectFieldSet rowFields, IReadOnlyDictionary<Guid, PickerTarget> targets, RecordDetailOutput output, CancellationToken cancellationToken)
    {
        var result = new List<Dictionary<string, JsonElement>>();
        var rowDisplay = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal);
        var rowAttrs = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>(StringComparer.Ordinal);
        foreach (var row in rows.OrderBy(RowId))
        {
            var values = Values(row, rowFields);
            values["id"] = JsonSerializer.SerializeToElement(RowId(row));
            result.Add(values);

            var rowKey = RowId(row).ToString("D");
            var labels = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var (extKey, name) in await ReferenceExistence.DisplayAsync(dependencies.ReferenceResolvers, rowFields, RowExt(row), cancellationToken).ConfigureAwait(false))
            {
                labels[extKey] = name;
            }

            if (targets.TryGetValue(RowTarget(row), out var target) && rowFields.Fields.Any(field => field.Key == TargetField))
            {
                labels[TargetField] = JsonSerializer.SerializeToElement(target.Label);
                rowAttrs[rowKey] = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.Ordinal)
                {
                    [TargetField] = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["isEnabled"] = JsonSerializer.SerializeToElement(target.IsEnabled) },
                };
            }

            if (labels.Count > 0)
            {
                rowDisplay[rowKey] = labels;
            }
        }

        output.Values[Key] = JsonSerializer.SerializeToElement(result);
        if (rowDisplay.Count > 0)
        {
            output.Display[Key] = rowDisplay;
        }

        if (rowAttrs.Count > 0)
        {
            output.Attrs[Key] = rowAttrs;
        }
    }
}

/// <summary>子表输出的收集器：行值写入记录的 <c>values</c>，显示名与属性写入 <c>detailDisplay</c> / <c>detailAttrs</c>。</summary>
public sealed class RecordDetailOutput
{
    internal RecordDetailOutput(Dictionary<string, JsonElement> values) => Values = values;

    public Dictionary<string, JsonElement> Values { get; }

    public Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>> Display { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>>> Attrs { get; } = new(StringComparer.Ordinal);
}
