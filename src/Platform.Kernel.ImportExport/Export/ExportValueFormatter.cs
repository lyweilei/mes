using System.Globalization;
using System.Text.Json;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Export;

/// <summary>
/// 把记录数据（契约 §6.1）中的字段值格式化为导出单元格的文本（契约 §7.5「导出显示文本而不是 ID / 选项值」，ADR 0016 #7）。
/// 所有单元格都写为文本：数值按十进制字符串原样保留精度，不经过 Excel 的双精度浮点。
/// </summary>
public sealed class ExportValueFormatter
{
    /// <summary>多选、附件等多个值之间的分隔符。</summary>
    public const string ListSeparator = "、";

    /// <summary>日期时间的写出格式（按 <see cref="TimeZone"/> 换算后）。</summary>
    public const string DateTimeFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>省略 <c>scale</c> 时的小数位数（契约 §3.4）。</summary>
    private const int DefaultScale = 6;

    private const string YesKey = "common.value.yes";
    private const string NoKey = "common.value.no";

    private readonly LocaleResources _texts;

    public ExportValueFormatter(LocaleResources texts, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(timeZone);
        _texts = texts;
        TimeZone = timeZone;
    }

    /// <summary>日期时间换算到的时区。</summary>
    public TimeZoneInfo TimeZone { get; }

    /// <summary>单元格文本；无值时为 <see langword="null"/>（空单元格）。</summary>
    public string? Format(FieldBase field, RecordData row)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(row);

        var type = field.EffectiveType;
        var display = row.Display is not null && row.Display.TryGetValue(field.Key, out var shown) ? shown : (JsonElement?)null;

        // 引用、附件导出显示文本（契约 §6.1 display）；缺显示文本时退回原值，不丢数据
        if (type == FieldType.Reference && display is { ValueKind: JsonValueKind.String } name)
        {
            return name.GetString();
        }

        if (type == FieldType.MultiReference && display is { ValueKind: JsonValueKind.Array } names)
        {
            return JoinOrNull(names.EnumerateArray().Select(Plain));
        }

        if (type is FieldType.Attachment or FieldType.Image && display is { ValueKind: JsonValueKind.Array } files)
        {
            return JoinOrNull(files.EnumerateArray().Select(Plain));
        }

        var value = ValueOf(row, field.Key);
        if (value is not { } element || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return type switch
        {
            FieldType.Decimal or FieldType.Money => FormatDecimal(element, field.Scale ?? DefaultScale),
            FieldType.DateTime => FormatDateTime(element),
            FieldType.Select => OptionText(field, element),
            FieldType.MultiSelect when element.ValueKind == JsonValueKind.Array =>
                JoinOrNull(element.EnumerateArray().Select(item => OptionText(field, item))),
            FieldType.Switch when element.ValueKind is JsonValueKind.True or JsonValueKind.False =>
                _texts.Text(element.GetBoolean() ? YesKey : NoKey),
            FieldType.Attachment or FieldType.Image when element.ValueKind == JsonValueKind.Array => JoinOrNull(element.EnumerateArray().Select(Plain)),
            _ => Plain(element),
        };
    }

    /// <summary>
    /// 小数按字段的 <c>scale</c> 补齐或去掉末尾的 0（<c>"12.500000"</c>，scale 3 → <c>"12.500"</c>）。
    /// 只做补零 / 去零，不舍入：舍入只能由内核在写入时完成（方案 §5.1），超出位数的非零小数原样保留。
    /// </summary>
    public static string FormatDecimal(string text, int scale)
    {
        ArgumentNullException.ThrowIfNull(text);
        var trimmed = text.Trim();
        if (!decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
        {
            return text;
        }

        var point = trimmed.IndexOf('.', StringComparison.Ordinal);
        var integer = point < 0 ? trimmed : trimmed[..point];
        var fraction = point < 0 ? string.Empty : trimmed[(point + 1)..];

        if (fraction.Length > scale)
        {
            fraction = fraction.TrimEnd('0');
        }

        if (fraction.Length < scale)
        {
            fraction = fraction.PadRight(scale, '0');
        }

        return fraction.Length == 0 ? integer : $"{integer}.{fraction}";
    }

    /// <summary>按字段键取值：自定义字段 <c>ext.{编码}</c> 位于 <c>values.ext</c> 对象下（契约 §3.2）。</summary>
    internal static JsonElement? ValueOf(RecordData row, string key)
    {
        if (CustomFields.CodeOf(key) is { } code)
        {
            return row.Values.TryGetValue(CustomFields.ColumnName, out var ext)
                && ext.ValueKind == JsonValueKind.Object
                && ext.TryGetProperty(code, out var value)
                ? value
                : null;
        }

        return row.Values.TryGetValue(key, out var system) ? system : null;
    }

    private static string FormatDecimal(JsonElement value, int scale) =>
        value.ValueKind == JsonValueKind.String ? FormatDecimal(value.GetString()!, scale) : Plain(value);

    private string FormatDateTime(JsonElement value)
    {
        var text = Plain(value);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant)
            ? TimeZoneInfo.ConvertTime(instant, TimeZone).ToString(DateTimeFormat, CultureInfo.InvariantCulture)
            : text;
    }

    /// <summary>选项值的显示名；不在选项中的值（如已删除的旧选项）原样输出，与前端一致。</summary>
    private string OptionText(FieldBase field, JsonElement value)
    {
        var text = Plain(value);
        var option = field.Options?.FirstOrDefault(item => string.Equals(item.Value, text, StringComparison.Ordinal));
        return option is null ? text : FieldLabels.Label(option, _texts);
    }

    private static string Plain(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        _ => value.GetRawText(),
    };

    private static string? JoinOrNull(IEnumerable<string> items)
    {
        var text = string.Join(ListSeparator, items);
        return text.Length == 0 ? null : text;
    }
}
