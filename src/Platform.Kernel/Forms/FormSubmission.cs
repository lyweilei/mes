using System.Text.Json;
using BuildingBlocks.Errors;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Forms;

/// <summary>
/// 保存时的服务端校验（契约 §4.3、§6.2，BE-009）：按与前端相同的表单 Schema 校验 <see cref="SaveRecordRequest.Values"/>。
/// 模块在新建 / 修改用例中调用，Schema 由 <see cref="FormSchemaBuilder"/> 按 <c>create</c> / <c>edit</c> 产出。
/// </summary>
/// <remarks>
/// 依次检查，前三类遇到即返回：
/// <list type="number">
/// <item>不认识（不在 Schema 中，含已删除、其他租户的自定义字段）或不可见的字段、提交了计算字段的值 → <c>perm.field.readonly</c>（参数 <c>field</c>）</item>
/// <item>只读字段的值与修改前不同 → <c>perm.field.readonly</c>；相同视为未修改、放行</item>
/// <item>值的 JSON 形态与类型不符、且不属于契约 §4.3 的类型校验（文本不是字符串、开关不是布尔、附件不是字符串数组；<c>ext</c> 不是对象）→ <c>common.request.invalid</c></item>
/// <item>规则校验（<see cref="FormValueValidator"/>）→ <c>common.validation.failed</c>，每个字段至多一条错误</item>
/// </list>
/// 修改时未提交的字段按修改前的值参与校验（未提交 ≠ 清空，ADR 0013 #7）；<c>null</c> 表示清空。
/// </remarks>
public static class FormSubmission
{
    /// <summary>校验保存请求的值。</summary>
    /// <param name="schema">按保存模式（<c>create</c> / <c>edit</c>）产出的表单 Schema。</param>
    /// <param name="submitted">提交的值（<see cref="SaveRecordRequest.Values"/>）。</param>
    /// <param name="previous">修改前的记录值（结构同 <see cref="RecordData.Values"/>）；新建时省略。</param>
    /// <param name="previousDetails">修改前各子表的行（子表键 → 按行顺序排列的 行 ID 与行的值）；新建时省略。顺序即库中的行序，只读子表据此判定是否被调序。用于判定行是否属于本单据、只读列是否被修改。</param>
    public static Result Validate(
        FormSchema schema, IReadOnlyDictionary<string, JsonElement> submitted, IReadOnlyDictionary<string, JsonElement>? previous = null,
        IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<Guid, IReadOnlyDictionary<string, JsonElement>>>>? previousDetails = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(submitted);

        var fields = schema.Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);
        var details = (schema.Details ?? []).ToDictionary(detail => detail.Key, StringComparer.Ordinal);
        if (CheckKeys(submitted, fields, details) is { } unknown)
        {
            return unknown;
        }

        var errors = new List<BuildingBlocks.Errors.FieldError>();
        foreach (var field in schema.Fields)
        {
            var original = previous is null ? null : RecordValues.Get(previous, field.Key);
            var submittedValue = RecordValues.Get(submitted, field.Key);
            // 只读字段新建时可原样回传 Schema 下发的内置默认值（如 BOM 状态「草稿」），其他值仍是越权
            var allowed = previous is null && field.Readonly == true ? field.DefaultValue : original;
            if (submittedValue is { } given && CheckSubmitted(field, given, allowed) is { } rejected)
            {
                return rejected;
            }

            var value = submittedValue ?? original;

            if (FormValueValidator.ValidateField(field, value, original) is { } error)
            {
                errors.Add(error);
            }
        }

        foreach (var detail in schema.Details ?? [])
        {
            if (DetailSubmission.Validate(detail, submitted, previousDetails, previous is null, errors) is { } rejected)
            {
                return rejected;
            }
        }

        return errors.Count == 0 ? Result.Ok() : AppError.Validation(errors);
    }

    /// <summary>提交的键都必须是 Schema 中的字段；<c>ext</c> 必须是对象（契约 §6.2：不认识的字段不静默忽略）。</summary>
    private static AppError? CheckKeys(
        IReadOnlyDictionary<string, JsonElement> submitted, Dictionary<string, FormFieldSchema> fields, Dictionary<string, FormDetail> details)
    {
        foreach (var (key, value) in submitted)
        {
            if (key == ExtensionValues.ValuesKey)
            {
                if (value.ValueKind != JsonValueKind.Object)
                {
                    return new AppError(CommonErrors.RequestInvalid, detail: $"{ExtensionValues.ValuesKey} 必须是对象");
                }

                foreach (var property in value.EnumerateObject())
                {
                    var customKey = CustomFields.KeyOf(property.Name);
                    if (!fields.TryGetValue(customKey, out var custom) || custom.Source != FieldSource.Custom)
                    {
                        return ExtensionValues.FieldReadonly(customKey);
                    }
                }
            }
            else if (details.ContainsKey(key))
            {
                // 子表整体由 DetailSubmission 校验
            }
            else if (!fields.TryGetValue(key, out var field) || field.Source != FieldSource.System)
            {
                return ExtensionValues.FieldReadonly(key);
            }
        }

        return null;
    }

    internal static AppError? CheckSubmitted(FormFieldSchema field, JsonElement value, JsonElement? original)
    {
        var isNull = value.ValueKind == JsonValueKind.Null;
        if (field.Type == FieldType.Formula && !isNull)
        {
            return ExtensionValues.FieldReadonly(field.Key);
        }

        if (field.Readonly == true && !SameValue(value, original))
        {
            return ExtensionValues.FieldReadonly(field.Key);
        }

        return isNull || HasShape(field.Type, value)
            ? null
            : new AppError(CommonErrors.RequestInvalid, detail: $"{field.Key} 的值不是 {field.Type} 类型应有的 JSON 形态");
    }

    /// <summary>只读字段是否未被修改：JSON 值相同；<c>null</c> 与缺省相同。</summary>
    internal static bool SameValue(JsonElement value, JsonElement? original)
    {
        var left = value.ValueKind == JsonValueKind.Null ? (JsonElement?)null : value;
        var right = original is { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } ? null : original;
        return (left, right) switch
        {
            (null, null) => true,
            ({ } a, { } b) => JsonElement.DeepEquals(a, b),
            _ => false,
        };
    }

    /// <summary>
    /// 契约 §4.3 不做类型校验、前端也不会产生其他形态的类型：形态不对说明请求本身有误（400 <c>common.request.invalid</c>）。
    /// 其余类型的形态由 <see cref="FormValueValidator"/> 作为字段错误报告（如整数字段提交字符串 → <c>validation.integer</c>）。
    /// </summary>
    private static bool HasShape(FieldType type, JsonElement value) => type switch
    {
        FieldType.Text or FieldType.Textarea => value.ValueKind == JsonValueKind.String,
        FieldType.Switch => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        FieldType.Attachment or FieldType.Image => value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String),
        _ => true,
    };
}
