using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Platform.Kernel.Numbering;

namespace Platform.Kernel.Numbering;

/// <summary>编码规则的纯函数：校验规则、渲染编码、计算流水的计数范围。无 I/O，单元测试直接覆盖。</summary>
internal static partial class NumberFormat
{
    public const int MaxSegments = 8;

    public const int MaxPrefixLength = 20;

    public const int MaxCategoryLength = 30;

    public const int MaxSerialLength = 12;

    /// <summary>北京时间（UTC+8）：没有指定业务日期时，日期段与流水重置按它计算。</summary>
    public static readonly TimeSpan BusinessOffset = TimeSpan.FromHours(8);

    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(BusinessOffset).DateTime);

    [GeneratedRegex("^[A-Za-z0-9_\\-./]+$")]
    private static partial Regex SafeText();

    public static bool IsSafeText(string value, int maxLength) => value.Length <= maxLength && value.Length > 0 && SafeText().IsMatch(value);

    /// <summary>校验规则；返回字段级错误（路径 <c>segments[i].xxx</c>）。</summary>
    public static IReadOnlyList<FieldError> Validate(IReadOnlyList<NumberingSegment> segments, IReadOnlyCollection<string> categoryKeys)
    {
        var errors = new List<FieldError>();
        if (segments.Count == 0 || segments.Count > MaxSegments)
        {
            errors.Add(FieldError.Validation("segments", segments.Count == 0 ? "validation.required" : "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxSegments }));
            return errors;
        }

        var serials = 0;
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            var path = $"segments[{index}]";
            switch (segment.Kind)
            {
                case NumberingSegmentKind.Prefix:
                    if (string.IsNullOrEmpty(segment.Text))
                    {
                        errors.Add(FieldError.Validation(path + ".text", "validation.required"));
                    }
                    else if (!IsSafeText(segment.Text, MaxPrefixLength))
                    {
                        errors.Add(FieldError.Validation(path + ".text", "validation.pattern"));
                    }

                    break;
                case NumberingSegmentKind.Date:
                    if (segment.DateFormat is not { } format || !Enum.IsDefined(format))
                    {
                        errors.Add(FieldError.Validation(path + ".dateFormat", "validation.required"));
                    }

                    break;
                case NumberingSegmentKind.Category:
                    if (segment.CategoryKey is null || !categoryKeys.Contains(segment.CategoryKey))
                    {
                        errors.Add(FieldError.Validation(path + ".categoryKey", "validation.pattern"));
                    }

                    break;
                case NumberingSegmentKind.Serial:
                    serials++;
                    if (segment.Length is not { } length || length < 1 || length > MaxSerialLength)
                    {
                        errors.Add(segment.Length is null or < 1
                            ? FieldError.Validation(path + ".length", "validation.min", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 1 })
                            : FieldError.Validation(path + ".length", "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxSerialLength }));
                    }
                    else if (segment.Start is { } start && (start < 0 || start > MaxSerial(length)))
                    {
                        errors.Add(start < 0
                            ? FieldError.Validation(path + ".start", "validation.min", new Dictionary<string, object?>(StringComparer.Ordinal) { ["min"] = 0 })
                            : FieldError.Validation(path + ".start", "validation.max", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = MaxSerial(length) }));
                    }

                    if (segment.Reset is { } reset && !Enum.IsDefined(reset))
                    {
                        errors.Add(FieldError.Validation(path + ".reset", "validation.pattern"));
                    }

                    break;
                default:
                    errors.Add(FieldError.Validation(path + ".kind", "validation.pattern"));
                    break;
            }
        }

        if (serials != 1)
        {
            errors.Add(FieldError.Validation("segments", "validation.pattern"));
        }

        return errors;
    }

    public static long MaxSerial(int length) => (long)Math.Pow(10, length) - 1;

    public static NumberingSegment SerialOf(IReadOnlyList<NumberingSegment> segments) =>
        segments.Single(segment => segment.Kind == NumberingSegmentKind.Serial);

    public static long StartOf(NumberingSegment serial) => serial.Start ?? 1;

    /// <summary>
    /// 计数范围键：除流水号外各段渲染后的文本 + 重置周期标记。同一个键共用一个计数器——
    /// 「按分类独立计数」「按日重置」都由它表达；规则改了前缀，键随之改变，不会与旧号冲突。
    /// </summary>
    public static Result<string> ScopeKey(IReadOnlyList<NumberingSegment> segments, NumberingContext? context, DateOnly date)
    {
        var rendered = Render(segments, context, date, serial: null);
        if (rendered.IsFailure)
        {
            return rendered.Error;
        }

        var reset = SerialOf(segments).Reset ?? NumberingReset.Never;
        var period = reset switch
        {
            NumberingReset.Daily => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            NumberingReset.Monthly => date.ToString("yyyyMM", CultureInfo.InvariantCulture),
            NumberingReset.Yearly => date.ToString("yyyy", CultureInfo.InvariantCulture),
            _ => "",
        };
        return rendered.Value + "|" + period;
    }

    /// <summary>渲染编码；<paramref name="serial"/> 为空时流水位置写 <c>#</c>（用于计数范围键与预览占位）。</summary>
    public static Result<string> Render(IReadOnlyList<NumberingSegment> segments, NumberingContext? context, DateOnly date, long? serial)
    {
        var builder = new StringBuilder();
        foreach (var segment in segments)
        {
            switch (segment.Kind)
            {
                case NumberingSegmentKind.Prefix:
                    builder.Append(segment.Text);
                    break;
                case NumberingSegmentKind.Date:
                    builder.Append(date.ToString(segment.DateFormat switch
                    {
                        NumberingDateFormat.Year => "yyyy",
                        NumberingDateFormat.YearMonth => "yyyyMM",
                        _ => "yyyyMMdd",
                    }, CultureInfo.InvariantCulture));
                    break;
                case NumberingSegmentKind.Category:
                    {
                        var key = segment.CategoryKey ?? "";
                        var args = new Dictionary<string, object?>(StringComparer.Ordinal) { ["category"] = key };
                        if (context?.Categories is null || !context.Categories.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                        {
                            return new AppError(NumberingErrors.CategoryRequired, args);
                        }

                        if (!IsSafeText(value.Trim(), MaxCategoryLength))
                        {
                            return new AppError(NumberingErrors.CategoryInvalid, args);
                        }

                        builder.Append(value.Trim());
                        break;
                    }

                default:
                    if (serial is { } number)
                    {
                        builder.Append(number.ToString(CultureInfo.InvariantCulture).PadLeft(segment.Length ?? 1, '0'));
                    }
                    else
                    {
                        builder.Append('#');
                    }

                    break;
            }
        }

        return builder.ToString();
    }
}
