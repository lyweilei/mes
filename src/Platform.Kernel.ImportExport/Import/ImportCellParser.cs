using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Platform.Kernel.Forms;
using Platform.Kernel.ImportExport.Export;
using Platform.Kernel.Metadata;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>一行解析的结果：保存请求形态的值、引用字段的显示文本、字段错误。</summary>
internal sealed record ParsedRow(IReadOnlyDictionary<string, JsonElement> Values, IReadOnlyDictionary<string, string> References, IReadOnlyList<FieldError> Errors);

/// <summary>
/// 把单元格文本转换成字段值并按表单规则校验（契约 §4.3）。转换是导出（<see cref="ExportValueFormatter"/>）的逆过程（ADR 0016 #7、ADR 0071 #3）：
/// 数量按十进制文本读取，不经过双精度；日期时间按平台时区换算；单选 / 多选按选项显示名匹配（也接受选项值）。
/// </summary>
internal sealed class ImportCellParser(LocaleResources texts, TimeZoneInfo timeZone)
{
    private static readonly string[] _dateFormats = ["yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d", "yyyy.MM.dd", "yyyyMMdd"];

    private static readonly string[] _dateTimeFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-M-d H:mm:ss", "yyyy-M-d H:mm", "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm", "yyyy/M/d H:mm:ss", "yyyy/M/d H:mm",
    ];

    private static readonly char[] _listSeparators = [ExportValueFormatter.ListSeparator[0], ',', '，', ';', '；', '\n'];

    private readonly HashSet<string> _yes = new(StringComparer.OrdinalIgnoreCase) { "是", "yes", "true", "y", "1", "√" };
    private readonly HashSet<string> _no = new(StringComparer.OrdinalIgnoreCase) { "否", "no", "false", "n", "0", "×" };

    /// <summary>单元格值 → 文本：去首尾空白，空白视为无值；数字、日期、布尔按不变区域性格式化。</summary>
    public static string? CellText(object? cell) => cell switch
    {
        null => null,
        string text => string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
        DateTime date => date.TimeOfDay == TimeSpan.Zero
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool flag => flag ? "TRUE" : "FALSE",
        double number => DoubleText(number),
        float number => DoubleText(number),
        decimal number => NumberText(number),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(cell, CultureInfo.InvariantCulture) is { Length: > 0 } other ? other.Trim() : null,
    };

    /// <summary>解析一行。<paramref name="cells"/> 与 <paramref name="columns"/> 一一对应（缺失的单元格为 <see langword="null"/>）。</summary>
    public ParsedRow Parse(IReadOnlyList<ImportColumn> columns, IReadOnlyList<string?> cells)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(cells);

        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var references = new Dictionary<string, string>(StringComparer.Ordinal);
        var ext = new JsonObject();
        var errors = new List<FieldError>();

        for (var index = 0; index < columns.Count; index++)
        {
            var field = columns[index].Field;
            var text = index < cells.Count ? cells[index] : null;
            var type = field.EffectiveType;

            if (type is FieldType.Reference or FieldType.MultiReference)
            {
                // 引用字段文件里只有显示文本（多引用是用分隔符连接的多个文本），由处理器解析成记录 ID
                if (text is not null)
                {
                    references[field.Key] = text;
                }
                else if (columns[index].Required)
                {
                    errors.Add(FieldError.Validation(field.Key, "validation.required"));
                }

                continue;
            }

            JsonElement? value = null;
            if (text is not null)
            {
                var converted = ConvertCell(field, type, text, out var error);
                if (error is not null)
                {
                    errors.Add(error);
                    continue;
                }

                value = converted;
            }

            var invalid = FormValueValidator.ValidateField(field, value);
            if (invalid is not null)
            {
                errors.Add(invalid);
                continue;
            }

            if (value is { } present)
            {
                if (CustomFields.CodeOf(field.Key) is { } code)
                {
                    ext[code] = JsonNode.Parse(present.GetRawText());
                }
                else
                {
                    values[field.Key] = present;
                }
            }
        }

        if (ext.Count > 0)
        {
            values[CustomFields.ColumnName] = JsonSerializer.SerializeToElement(ext);
        }

        return new ParsedRow(values, references, errors);
    }

    /// <summary>浮点数转文本：在 decimal 范围内按 decimal 输出（避免 1E-05 之类的科学计数法），超出范围（或 NaN / 无穷）时用往返格式，交给字段校验报错而不是抛异常。</summary>
    private static string DoubleText(double number) =>
        Math.Abs(number) < 7.9e28 ? NumberText((decimal)number) : number.ToString("R", CultureInfo.InvariantCulture);

    private static string NumberText(decimal number) => number.ToString(CultureInfo.InvariantCulture);

    private JsonElement? ConvertCell(FormFieldSchema field, FieldType type, string text, out FieldError? error)
    {
        error = null;
        switch (type)
        {
            case FieldType.Integer:
                if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                {
                    return JsonSerializer.SerializeToElement(integer);
                }

                // Excel 数字格式化后的「12.0」按整数读取
                if (decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var whole) && whole == decimal.Truncate(whole) && Math.Abs(whole) < long.MaxValue)
                {
                    return JsonSerializer.SerializeToElement((long)whole);
                }

                error = FieldError.Validation(field.Key, "validation.integer");
                return null;

            case FieldType.Decimal:
            case FieldType.Money:
                // 文本原样交给表单校验（形状、位数）；不舍入（舍入只能由内核在写入时完成，方案 §5.1）
                return JsonSerializer.SerializeToElement(text);

            case FieldType.Date:
                if (TryDate(text, out var date))
                {
                    return JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                }

                error = FieldError.Validation(field.Key, "validation.date");
                return null;

            case FieldType.DateTime:
                if (TryDateTime(text, out var instant))
                {
                    return JsonSerializer.SerializeToElement(instant.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
                }

                error = FieldError.Validation(field.Key, "validation.date");
                return null;

            case FieldType.Select:
                return JsonSerializer.SerializeToElement(OptionValue(field, text));

            case FieldType.MultiSelect:
                return JsonSerializer.SerializeToElement(
                    text.Split(_listSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(item => OptionValue(field, item)).ToArray());

            case FieldType.Switch:
                if (_yes.Contains(text) || text == texts.Text("common.value.yes"))
                {
                    return JsonSerializer.SerializeToElement(true);
                }

                if (_no.Contains(text) || text == texts.Text("common.value.no"))
                {
                    return JsonSerializer.SerializeToElement(false);
                }

                error = FieldError.Validation(field.Key, "validation.option_invalid");
                return null;

            default:
                return JsonSerializer.SerializeToElement(text);
        }
    }

    /// <summary>选项显示名 → 选项值；匹配不到时原样返回，交给表单校验报 <c>validation.option_invalid</c>。</summary>
    private string OptionValue(FormFieldSchema field, string text)
    {
        var options = field.Options ?? [];
        var byLabel = options.FirstOrDefault(option => string.Equals(FieldLabels.Label(option, texts), text, StringComparison.Ordinal));
        if (byLabel is not null)
        {
            return byLabel.Value;
        }

        return options.FirstOrDefault(option => string.Equals(option.Value, text, StringComparison.Ordinal))?.Value ?? text;
    }

    private static bool TryDate(string text, out DateTime date)
    {
        if (DateTime.TryParseExact(text, _dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        // Excel 里日期单元格被读成带时间的文本
        if (DateTime.TryParseExact(text, _dateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var withTime))
        {
            date = withTime.Date;
            return true;
        }

        return false;
    }

    private bool TryDateTime(string text, out DateTimeOffset instant)
    {
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.RoundtripKind, out var withOffset) && HasOffset(text))
        {
            instant = TimeZoneInfo.ConvertTime(withOffset, timeZone);
            return true;
        }

        if (DateTime.TryParseExact(text, _dateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            || DateTime.TryParseExact(text, _dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out local))
        {
            instant = new DateTimeOffset(local, timeZone.GetUtcOffset(local));
            return true;
        }

        instant = default;
        return false;
    }

    private static bool HasOffset(string text) => text.EndsWith('Z') || text.Length > 6 && (text[^6] is '+' or '-') && text[^3] == ':';
}
