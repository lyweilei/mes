using System.Text.Json;
using BuildingBlocks.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Forms;

/// <summary>一次保存里某张子表的行变更（契约 §4.4 保存语义：整单提交，按 <c>id</c> 对比）。</summary>
/// <param name="Added">新增的行：提交数组中的下标。</param>
/// <param name="Modified">修改的行：下标与行 ID（包含值没有变化的行，由模块自行比较）。</param>
/// <param name="DeletedIds">库里有而请求里没有的行 ID。</param>
public sealed record DetailChanges(IReadOnlyList<int> Added, IReadOnlyList<(int Index, Guid Id)> Modified, IReadOnlyList<Guid> DeletedIds);

/// <summary>明细子表行的读取与按 <c>id</c> 对比（契约 §4.4，ADR 0057 #3）。模块不各写一套。</summary>
public static class DetailRows
{
    /// <summary>读出子表的行；不是对象数组、行 <c>id</c> 不是 UUID 或为空 GUID 时返回 <see langword="null"/>。<c>id</c> 为 null / 缺省的行 ID 为 <see langword="null"/>。</summary>
    public static IReadOnlyList<(Guid? Id, JsonElement Row)>? Read(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var rows = new List<(Guid?, JsonElement)>();
        foreach (var row in value.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            Guid? id = null;
            if (row.TryGetProperty("id", out var idValue) && idValue.ValueKind != JsonValueKind.Null)
            {
                if (idValue.ValueKind != JsonValueKind.String || !Guid.TryParse(idValue.GetString(), out var parsed) || parsed == Guid.Empty)
                {
                    return null;
                }

                id = parsed;
            }

            rows.Add((id, row));
        }

        return rows;
    }

    /// <summary>
    /// 按 <c>id</c> 对比：<c>id</c> 为空的新增；有 <c>id</c> 的修改；<paramref name="existingIds"/> 中没有出现在提交里的删除。
    /// 提交的 <c>id</c> 不属于 <paramref name="existingIds"/> 或重复出现时抛 <see cref="ArgumentException"/>（应先经 <see cref="FormSubmission.Validate"/>）。
    /// </summary>
    public static DetailChanges Diff(IReadOnlyCollection<Guid> existingIds, IReadOnlyList<(Guid? Id, JsonElement Row)> submitted)
    {
        ArgumentNullException.ThrowIfNull(existingIds);
        ArgumentNullException.ThrowIfNull(submitted);

        var existing = existingIds.ToHashSet();
        var seen = new HashSet<Guid>();
        var added = new List<int>();
        var modified = new List<(int, Guid)>();
        for (var index = 0; index < submitted.Count; index++)
        {
            if (submitted[index].Id is not { } id)
            {
                added.Add(index);
            }
            else if (!existing.Contains(id) || !seen.Add(id))
            {
                throw new ArgumentException($"行 {id} 不属于本单据或重复提交", nameof(submitted));
            }
            else
            {
                modified.Add((index, id));
            }
        }

        return new DetailChanges(added, modified, [.. existingIds.Where(id => !seen.Contains(id))]);
    }
}

/// <summary>子表行的服务端校验（契约 §4.4、§8）：行归属、列权限与只读、逐格规则、行数限制。</summary>
internal static class DetailSubmission
{
    /// <summary>
    /// 校验一张子表；返回非空表示请求本身有误 / 越权（直接结束）；格子与行数错误追加到 <paramref name="errors"/>。
    /// 修改时请求没有带这张子表即视为未修改。
    /// </summary>
    public static Result? Validate(
        FormDetail detail, IReadOnlyDictionary<string, JsonElement> submitted,
        IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>>? previousDetails,
        bool isCreate, List<FieldError> errors)
    {
        IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>> previousList =
            previousDetails is not null && previousDetails.TryGetValue(detail.Key, out var found) ? found : [];
        var previousRows = previousList.ToDictionary(row => row.Key, row => row.Value);

        if (!submitted.TryGetValue(detail.Key, out var value) || value.ValueKind == JsonValueKind.Null && !isCreate)
        {
            return isCreate ? CheckRowCount(detail, 0, errors) : null;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return CheckRowCount(detail, 0, errors);
        }

        if (DetailRows.Read(value) is not { } rows)
        {
            return Reject(new AppError(CommonErrors.RequestInvalid, detail: $"{detail.Key} 必须是行对象的数组，行 id 为 UUID 或 null"));
        }

        var columns = detail.Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);
        var seen = new HashSet<Guid>();
        for (var index = 0; index < rows.Count; index++)
        {
            var (id, row) = rows[index];
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in row.EnumerateObject().Where(property => property.Name != "id"))
            {
                if (!values.TryAdd(property.Name, property.Value))
                {
                    return Reject(new AppError(CommonErrors.RequestInvalid, detail: $"{detail.Key} 的行里 {property.Name} 重复"));
                }
            }

            if (CheckColumnKeys(detail.Key, values, columns) is { } unknown)
            {
                return unknown;
            }

            IReadOnlyDictionary<string, JsonElement>? original = null;
            if (id is { } rowId)
            {
                if (!previousRows.TryGetValue(rowId, out original) || !seen.Add(rowId))
                {
                    errors.Add(FieldError.Validation($"{detail.Key}[{index}]", "validation.row_unknown"));
                    continue;
                }
            }

            foreach (var column in detail.Fields)
            {
                var path = $"{detail.Key}[{index}].{column.Key}";
                var originalValue = original is null ? null : RecordValues.Get(original, column.Key);
                var given = RecordValues.Get(values, column.Key);
                if (given is { } cell && CheckCell(column, cell, originalValue, isNewRow: original is null) is { } rejected)
                {
                    return Reject(rejected);
                }

                if (FormValueValidator.ValidateField(column, given ?? originalValue, originalValue) is { } error)
                {
                    errors.Add(error with { Field = path });
                }
            }
        }

        // 只读子表：不能增删行、不能调序
        if (detail.Readonly == true
            && (rows.Count != previousList.Count || rows.Any(row => row.Id is null) || !rows.Select(row => row.Id!.Value).SequenceEqual(previousList.Select(row => row.Key))))
        {
            return Reject(ExtensionValues.FieldReadonly(detail.Key));
        }

        return CheckRowCount(detail, rows.Count, errors);
    }

    private static Result? CheckRowCount(FormDetail detail, int count, List<FieldError> errors)
    {
        if (detail.MinRows is { } min && count < min)
        {
            errors.Add(FieldError.Validation(detail.Key, "validation.min_rows", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = min }));
        }
        else if (detail.MaxRows is { } max && count > max)
        {
            errors.Add(FieldError.Validation(detail.Key, "validation.max_rows", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = max }));
        }

        return null;
    }

    /// <summary>行里的键必须是子表的列（自定义列在行的 <c>ext</c> 下）；<c>ext</c> 必须是对象。</summary>
    private static Result? CheckColumnKeys(string detailKey, Dictionary<string, JsonElement> values, Dictionary<string, FormFieldSchema> columns)
    {
        foreach (var (key, value) in values)
        {
            if (key == ExtensionValues.ValuesKey)
            {
                if (value.ValueKind != JsonValueKind.Object)
                {
                    return Reject(new AppError(CommonErrors.RequestInvalid, detail: $"{detailKey} 行的 {ExtensionValues.ValuesKey} 必须是对象"));
                }

                foreach (var property in value.EnumerateObject())
                {
                    var customKey = CustomFields.KeyOf(property.Name);
                    if (!columns.TryGetValue(customKey, out var custom) || custom.Source != FieldSource.Custom)
                    {
                        return Reject(ExtensionValues.FieldReadonly($"{detailKey}.{customKey}"));
                    }
                }
            }
            else if (!columns.TryGetValue(key, out var column) || column.Source != FieldSource.System)
            {
                return Reject(ExtensionValues.FieldReadonly($"{detailKey}.{key}"));
            }
        }

        return null;
    }

    /// <summary>
    /// 单元格的越权与形态检查：公式列不能提交值；只读列已有行的值不能变，新行只能为空或等于默认值；形态同表头。
    /// </summary>
    private static AppError? CheckCell(FormFieldSchema column, JsonElement value, JsonElement? original, bool isNewRow)
    {
        if (isNewRow && column.Readonly == true && column.Type != FieldType.Formula)
        {
            var allowed = column.DefaultValue is { } defaultValue && FormSubmission.SameValue(value, defaultValue);
            if (value.ValueKind != JsonValueKind.Null && !allowed)
            {
                return ExtensionValues.FieldReadonly(column.Key);
            }

            return null;
        }

        return FormSubmission.CheckSubmitted(column, value, original);
    }

    private static Result Reject(AppError error) => error;
}
