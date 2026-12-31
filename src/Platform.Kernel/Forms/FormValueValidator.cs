using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Platform.Kernel.Schemas;

using FieldError = BuildingBlocks.Errors.FieldError;

namespace Platform.Kernel.Forms;

/// <summary>
/// 表单值校验（契约 §4.3）：与前端 <c>packages/shared</c> 的 <c>validateField</c> / <c>validateFormValues</c> 逐条一致，
/// 两端用同一批用例 <c>docs/contracts/samples/validation-cases.json</c> 测试（PRD F-K02「页面校验与服务端校验结果一致」）。
/// </summary>
/// <remarks>
/// 每个字段只报第一条错误，检查顺序：必填 → 值的类型（integer / decimal / date / 选项 / 引用）→ 小数位数 →
/// 最少 / 最多字数 → 最小 / 最大值 → 正则。只有「有值」时才检查类型与规则；计算字段不校验。
/// 引用记录是否存在且启用、编码唯一等只有服务端能判定的规则不在这里（由各用例在保存时判定）。
/// </remarks>
public static partial class FormValueValidator
{
    /// <summary>正则匹配超时（契约 §4.3：C# 端必须设置）。超时按「格式不正确」处理。</summary>
    public static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>JS 安全整数上限（契约 §3.1）。</summary>
    private const long MaxSafeInteger = 9007199254740991;

    /// <summary>省略 <c>scale</c> 时的小数位数（<c>numeric(18,6)</c>）。</summary>
    private const int MaxScale = 6;

    /// <summary>校验一个字段的值，通过返回 <see langword="null"/>。</summary>
    /// <param name="field">字段。</param>
    /// <param name="value">值；<see langword="null"/>、JSON <c>null</c> 与缺省都视为「无值」。</param>
    /// <param name="original">修改前的值（编辑时为记录原值，新建时省略），用于判定停用选项。</param>
    public static FieldError? ValidateField(FormFieldSchema field, JsonElement? value, JsonElement? original = null)
    {
        ArgumentNullException.ThrowIfNull(field);

        if (field.Type == FieldType.Formula)
        {
            return null;
        }

        if (IsEmptyValue(value))
        {
            return field.Required == true ? Fail(field.Key, "validation.required") : null;
        }

        var present = value!.Value; // IsEmptyValue 已排除 null
        return CheckType(field, present, Present(original)) ?? CheckRules(field, present);
    }

    /// <summary>
    /// 校验整张表单（计算字段除外），返回全部字段错误，顺序同 <see cref="FormSchema.Fields"/>。
    /// <paramref name="original"/> 为记录修改前的值（编辑时传入记录的 values），用于判定停用选项。
    /// </summary>
    public static IReadOnlyList<FieldError> ValidateValues(
        FormSchema schema, IReadOnlyDictionary<string, JsonElement> values, IReadOnlyDictionary<string, JsonElement>? original = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(values);

        var errors = new List<FieldError>();
        foreach (var field in schema.Fields)
        {
            var error = ValidateField(field, RecordValues.Get(values, field.Key), original is null ? null : RecordValues.Get(original, field.Key));
            if (error is not null)
            {
                errors.Add(error);
            }
        }

        return errors;
    }

    /// <summary>「未填」：null、缺省、空字符串、只含空白的字符串、空数组（契约 §4.3）。空白的范围同 ECMAScript <c>\s</c>。</summary>
    public static bool IsEmptyValue(JsonElement? value)
    {
        if (Present(value) is not { } element)
        {
            return true;
        }

        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()!.All(IsEcmaScriptWhiteSpace), // String 类型的值不为 null
            JsonValueKind.Array => element.GetArrayLength() == 0,
            _ => false,
        };
    }

    /// <summary>ECMAScript <c>\s</c>：WhiteSpace + LineTerminator（与 .NET <c>char.IsWhiteSpace</c> 相比多 U+FEFF、少 U+0085）。</summary>
    private static bool IsEcmaScriptWhiteSpace(char c) =>
        c is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or '\u00A0' or '\u1680' or '\u2028' or '\u2029'
            or '\u202F' or '\u205F' or '\u3000' or '\uFEFF'
        || c is >= '\u2000' and <= '\u200A';

    private static JsonElement? Present(JsonElement? value) =>
        value is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } element ? element : null;

    private static FieldError? CheckType(FormFieldSchema field, JsonElement value, JsonElement? original)
    {
        var key = field.Key;
        switch (field.Type)
        {
            case FieldType.Integer:
                return TryGetSafeInteger(value, out _) ? null : Fail(key, "validation.integer");

            case FieldType.Decimal:
            case FieldType.Money:
                {
                    if (StringOf(value) is not { } text || !DecimalShape().IsMatch(text))
                    {
                        return Fail(key, "validation.decimal");
                    }

                    var scale = field.Scale ?? MaxScale;
                    var point = text.IndexOf('.', StringComparison.Ordinal);
                    var fraction = point < 0 ? 0 : text.Length - point - 1;
                    return fraction > scale ? Fail(key, "validation.decimal_scale", ("scale", scale)) : null;
                }

            case FieldType.Date:
                return StringOf(value) is { } date && IsDate(date) ? null : Fail(key, "validation.date");

            case FieldType.DateTime:
                return StringOf(value) is { } dateTime && IsDateTime(dateTime) ? null : Fail(key, "validation.date");

            case FieldType.Select:
                return IsSelectable(field, StringOf(value), original is { } previous ? StringOf(previous) : null)
                    ? null
                    : Fail(key, "validation.option_invalid");

            case FieldType.MultiSelect:
                {
                    if (value.ValueKind != JsonValueKind.Array)
                    {
                        return Fail(key, "validation.option_invalid");
                    }

                    var kept = original is { ValueKind: JsonValueKind.Array } originalItems
                        ? originalItems.EnumerateArray().Select(StringOf).OfType<string>().ToHashSet(StringComparer.Ordinal)
                        : [];
                    var items = value.EnumerateArray().Select(StringOf).ToList();
                    var valid = items.All(item => item is not null)
                        && items.Distinct(StringComparer.Ordinal).Count() == items.Count
                        && items.All(item => IsSelectable(field, item, kept.Contains(item!) ? item : null)); // 上一条已排除 null
                    return valid ? null : Fail(key, "validation.option_invalid");
                }

            case FieldType.MultiReference:
                {
                    if (value.ValueKind != JsonValueKind.Array)
                    {
                        return Fail(key, "validation.reference_invalid");
                    }

                    var ids = value.EnumerateArray().Select(StringOf).ToList();
                    var valid = ids.All(item => item is not null && UuidPattern().IsMatch(item))
                        && ids.Distinct(StringComparer.Ordinal).Count() == ids.Count;
                    return valid ? null : Fail(key, "validation.reference_invalid");
                }

            case FieldType.Reference:
                return StringOf(value) is { } id && UuidPattern().IsMatch(id) ? null : Fail(key, "validation.reference_invalid");

            default:
                return null;
        }
    }

    /// <summary>选项存在；停用的选项只能是原值。</summary>
    private static bool IsSelectable(FormFieldSchema field, string? value, string? original)
    {
        if (value is null)
        {
            return false;
        }

        var option = (field.Options ?? []).FirstOrDefault(item => string.Equals(item.Value, value, StringComparison.Ordinal));
        return option is not null && (option.Disabled != true || string.Equals(value, original, StringComparison.Ordinal));
    }

    private static FieldError? CheckRules(FormFieldSchema field, JsonElement value)
    {
        if (field.Rules is not { } rules)
        {
            return null;
        }

        var key = field.Key;

        if (field.Type is FieldType.Text or FieldType.Textarea && StringOf(value) is { } text)
        {
            var length = text.EnumerateRunes().Count();
            if (rules.MinLength is { } minLength && length < minLength)
            {
                return Fail(key, "validation.min_length", ("min", minLength));
            }

            if (rules.MaxLength is { } maxLength && length > maxLength)
            {
                return Fail(key, "validation.max_length", ("max", maxLength));
            }
        }

        if (field.Type is FieldType.Integer or FieldType.Decimal or FieldType.Money && TryGetNumber(field.Type, value, out var number))
        {
            if (rules.Min is { } min && TryParseDecimal(min, out var minValue) && number < minValue)
            {
                return Fail(key, "validation.min", ("min", min));
            }

            if (rules.Max is { } max && TryParseDecimal(max, out var maxValue) && number > maxValue)
            {
                return Fail(key, "validation.max", ("max", max));
            }
        }

        if (field.Type == FieldType.Text && rules.Pattern is { } pattern && StringOf(value) is { } input && !MatchesPattern(pattern, input))
        {
            return Fail(key, "validation.pattern");
        }

        return null;
    }

    /// <summary>
    /// 整串匹配（契约 §4.3）：<c>^(?:pattern)</c> 加串尾锚点，ECMAScript 语法。串尾用 <c>\z</c> 而不是 <c>$</c>：
    /// .NET 的 <c>$</c> 还能匹配末尾换行之前的位置，JS 不能。语法错误时放行（与前端一致，Schema 检查器另行报告）；超时按不匹配处理。
    /// </summary>
    private static bool MatchesPattern(string pattern, string input)
    {
        try
        {
            return Regex.IsMatch(input, $"^(?:{pattern})\\z", RegexOptions.ECMAScript, PatternTimeout);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    /// <summary>整数：JSON 数字、数学上是整数（<c>1.0</c> 与 JS 一样算整数）且在安全范围内。</summary>
    internal static bool TryGetSafeInteger(JsonElement value, out long result)
    {
        result = 0;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var number)
            || number != decimal.Truncate(number) || Math.Abs(number) > MaxSafeInteger)
        {
            return false;
        }

        result = (long)number;
        return true;
    }

    /// <summary>类型检查已通过的数值；小数字符串至多 18 位有效数字，在 <see cref="decimal"/> 范围内精确表示。</summary>
    private static bool TryGetNumber(FieldType type, JsonElement value, out decimal number)
    {
        if (type == FieldType.Integer)
        {
            var ok = TryGetSafeInteger(value, out var integer);
            number = integer;
            return ok;
        }

        number = 0;
        return StringOf(value) is { } text && TryParseDecimal(text, out number);
    }

    private static bool TryParseDecimal(string value, out decimal result) =>
        decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);

    /// <summary>合法日期 <c>YYYY-MM-DD</c>（契约 §3.1）。</summary>
    internal static bool IsDate(string value) =>
        DatePattern().IsMatch(value)
        && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>ISO 8601 带偏移的日期时间，日期部分合法（契约 §3.1）。</summary>
    internal static bool IsDateTime(string value) =>
        DateTimePattern().IsMatch(value)
        && IsDate(value[..10])
        && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static string? StringOf(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static FieldError Fail(string field, string code, (string Name, object Value)? arg = null) =>
        FieldError.Validation(
            field,
            code,
            arg is { } item ? new Dictionary<string, object?>(StringComparer.Ordinal) { [item.Name] = item.Value } : null);

    /// <summary>小数的形状：整数部分至多 12 位；小数位数另按 scale 判定（numeric(18,6)）。只认 ASCII 数字。</summary>
    [GeneratedRegex(@"^-?[0-9]{1,12}(\.[0-9]+)?\z")]
    private static partial Regex DecimalShape();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}\z")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,7})?)?(Z|[+-][0-9]{2}:[0-9]{2})\z")]
    private static partial Regex DateTimePattern();

    [GeneratedRegex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z")]
    private static partial Regex UuidPattern();
}
