using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Errors;
using Platform.Kernel.Schemas;

namespace Platform.Kernel.Metadata;

/// <summary>
/// 业务表 <c>ext</c> 列（<c>BuildingBlocks.Metadata.IExtensible.Ext</c>）与记录数据（契约 §6）之间的转换，由内核定义一次，模块不自行解读 <c>ext</c>（ADR 0013）。
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>读：只给出当前租户未删除的自定义字段的值；已删除字段的历史值保留在库中但不再展示（ADR 0009 #6）。</item>
/// <item>写：只接受未删除的自定义字段；未提交的键保持原值，<c>null</c> 清空该字段；已删除字段的历史值原样保留。</item>
/// <item>写入时只检查值的 JSON 形态（字符串 / 整数 / 布尔 / 字符串数组）；必填、长度、范围、格式、选项等规则由表单 Schema 的服务端校验
/// <see cref="Forms.FormSubmission"/> 负责，模块应先调用它再合并（ADR 0014）。</item>
/// </list>
/// </remarks>
public static class ExtensionValues
{
    /// <summary>记录数据中自定义字段值所在的键（契约 §3.2：<c>values.ext</c>）。</summary>
    public const string ValuesKey = "ext";

    /// <summary>取出要展示的自定义字段值（键为字段编码），按字段清单的顺序。</summary>
    public static JsonObject Visible(JsonObject stored, ObjectFieldSet fields)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(fields);

        var visible = new JsonObject();
        foreach (var code in ActiveCustomCodes(fields).Keys)
        {
            if (stored.TryGetPropertyValue(code, out var value) && value is not null)
            {
                visible[code] = value.DeepClone();
            }
        }

        return visible;
    }

    /// <summary>
    /// 把提交的 <c>values.ext</c> 合并到库中的值上，返回新的 <c>ext</c> 对象（<paramref name="stored"/> 不变）。
    /// 未知或已删除的字段返回 <c>perm.field.readonly</c>（契约 §6.2：不静默忽略）；形态不对返回 <c>common.request.invalid</c>。
    /// </summary>
    public static Result<JsonObject> Merge(JsonObject stored, JsonElement submitted, ObjectFieldSet fields)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(fields);

        if (submitted.ValueKind != JsonValueKind.Object)
        {
            return new AppError(CommonErrors.RequestInvalid, detail: $"{ValuesKey} 必须是对象");
        }

        var active = ActiveCustomCodes(fields);
        var merged = (JsonObject)stored.DeepClone();
        foreach (var property in submitted.EnumerateObject())
        {
            var key = CustomFields.KeyOf(property.Name);
            if (!active.TryGetValue(property.Name, out var type))
            {
                return FieldReadonly(key);
            }

            if (property.Value.ValueKind == JsonValueKind.Null)
            {
                merged.Remove(property.Name);
                continue;
            }

            if (type == FieldType.Formula)
            {
                return FieldReadonly(key);
            }

            if (!HasShapeOf(type, property.Value))
            {
                return new AppError(CommonErrors.RequestInvalid, detail: $"{key} 的值不是 {type} 类型应有的 JSON 形态");
            }

            // 整数统一存为整数字面量（1.0 与 JS 一样视为整数 1，契约 §4.3）
            merged[property.Name] = type == FieldType.Integer && Forms.FormValueValidator.TryGetSafeInteger(property.Value, out var integer)
                ? JsonValue.Create(integer)
                : JsonNode.Parse(property.Value.GetRawText());
        }

        return merged;
    }

    /// <summary>字段没有修改权限（契约 §6.2）。参数 <c>field</c> 为字段键。</summary>
    public static AppError FieldReadonly(string fieldKey) =>
        new(PermErrors.FieldReadonly, new Dictionary<string, object?>(StringComparer.Ordinal) { ["field"] = fieldKey });

    private static Dictionary<string, FieldType> ActiveCustomCodes(ObjectFieldSet fields) =>
        fields.Fields
            .Where(field => field.Source == FieldSource.Custom)
            .Select(field => (Code: CustomFields.CodeOf(field.Key), field.Type))
            .Where(item => item.Code is not null)
            .ToDictionary(item => item.Code!, item => item.Type, StringComparer.Ordinal); // 上一行已过滤 null

    /// <summary>值的 JSON 形态（契约 §3.1）。</summary>
    private static bool HasShapeOf(FieldType type, JsonElement value) => type switch
    {
        FieldType.Integer => Forms.FormValueValidator.TryGetSafeInteger(value, out _),
        FieldType.Switch => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        FieldType.MultiSelect or FieldType.Attachment or FieldType.Image =>
            value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String),
        _ => value.ValueKind == JsonValueKind.String,
    };
}
