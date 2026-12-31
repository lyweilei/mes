using System.Globalization;
using System.Text;

namespace Platform.Kernel.Printing;

/// <summary>
/// v2 版面的展示格式（方案 §4.4）：数字（小数位、千分位、中文大写）、日期（8 种展示形式，按工厂时区）。纯函数；
/// 数据源给的值已是「可直接印出的文本」，这里只在模板要求时二次展示，解析不了的值原样返回。
/// 数量舍入只能由内核完成：未指定小数位数时不改动数字的位数。
/// </summary>
internal static class PrintValueFormatter
{
    private static readonly string[] _digits = ["零", "壹", "贰", "叁", "肆", "伍", "陆", "柒", "捌", "玖"];
    private static readonly string[] _smallUnits = ["", "拾", "佰", "仟"];
    private static readonly string[] _groupUnits = ["", "万", "亿", "万亿"];

    /// <summary>按格式展示一个值；<paramref name="format"/> 为空或默认时原样返回。</summary>
    public static string Format(string? raw, string? format, string? dateForm, bool thousands, bool uppercase, int? decimals, TimeZoneInfo zone)
    {
        var text = raw ?? string.Empty;
        return format switch
        {
            PrintFormats.Number => Number(text, thousands, uppercase, decimals),
            PrintFormats.Date => Date(text, dateForm, zone),
            _ => text,
        };
    }

    /// <summary>数字：先按小数位数（四舍五入，远离零）整理，再千分位或中文大写（互斥，大写优先）。</summary>
    public static string Number(string raw, bool thousands, bool uppercase, int? decimals)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || !decimal.TryParse(trimmed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return raw;
        }

        var text = trimmed;
        if (decimals is { } places)
        {
            value = Math.Round(value, places, MidpointRounding.AwayFromZero);
            text = value.ToString("F" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        if (uppercase)
        {
            return ChineseCapital(value) ?? text;
        }

        return thousands ? Group(text) : text;
    }

    /// <summary>整数部分每三位加逗号，小数部分与符号保持原样。</summary>
    public static string Group(string number)
    {
        var sign = number.StartsWith('-') || number.StartsWith('+') ? number[..1] : string.Empty;
        var body = number[sign.Length..];
        var dot = body.IndexOf('.', StringComparison.Ordinal);
        var integer = dot < 0 ? body : body[..dot];
        var fraction = dot < 0 ? string.Empty : body[dot..];
        var builder = new StringBuilder(integer.Length + (integer.Length / 3));
        for (var index = 0; index < integer.Length; index++)
        {
            if (index > 0 && (integer.Length - index) % 3 == 0)
            {
                builder.Append(',');
            }

            builder.Append(integer[index]);
        }

        return sign + builder + fraction;
    }

    /// <summary>中文大写金额（元角分，分以下四舍五入）；超出支持范围（≥ 10^16）返回 <see langword="null"/>。</summary>
    public static string? ChineseCapital(decimal amount)
    {
        var rounded = Math.Round(Math.Abs(amount), 2, MidpointRounding.AwayFromZero);
        if (rounded >= 10_000_000_000_000_000m)
        {
            return null;
        }

        var integer = (ulong)Math.Truncate(rounded);
        var cents = (int)Math.Round((rounded - integer) * 100, MidpointRounding.AwayFromZero);
        var jiao = cents / 10;
        var fen = cents % 10;
        var sign = amount < 0 && rounded > 0 ? "负" : string.Empty;

        if (cents == 0)
        {
            return sign + (integer == 0 ? "零" : IntegerCapital(integer)) + "元整";
        }

        var builder = new StringBuilder(sign);
        if (integer > 0)
        {
            builder.Append(IntegerCapital(integer)).Append('元');
            if (jiao == 0)
            {
                builder.Append('零');
            }
        }

        if (jiao > 0)
        {
            builder.Append(_digits[jiao]).Append('角');
        }

        if (fen > 0)
        {
            builder.Append(_digits[fen]).Append('分');
        }

        return builder.ToString();
    }

    private static string IntegerCapital(ulong value)
    {
        var digits = value.ToString(CultureInfo.InvariantCulture);
        var builder = new StringBuilder();
        var zeroPending = false;
        var groupHasValue = false;
        for (var index = 0; index < digits.Length; index++)
        {
            var position = digits.Length - 1 - index;
            var digit = digits[index] - '0';
            if (digit == 0)
            {
                zeroPending = builder.Length > 0;
            }
            else
            {
                if (zeroPending)
                {
                    builder.Append('零');
                    zeroPending = false;
                }

                builder.Append(_digits[digit]).Append(_smallUnits[position % 4]);
                groupHasValue = true;
            }

            if (position % 4 == 0)
            {
                if (groupHasValue)
                {
                    builder.Append(_groupUnits[position / 4]);
                }

                groupHasValue = false;
            }
        }

        return builder.ToString();
    }

    /// <summary>日期 / 时间：能解析就按展示形式输出（带偏移的换算到工厂时区），否则原样返回。</summary>
    public static string Date(string raw, string? dateForm, TimeZoneInfo zone)
    {
        var form = dateForm ?? "yyyy-MM-dd";
        if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return raw;
        }

        // 只有日期（没有时间与偏移）的值不做时区换算，否则会随时区跳一天
        var hasOffset = raw.Contains('+', StringComparison.Ordinal) || raw.EndsWith('Z') || raw.LastIndexOf('-') > 9;
        var local = hasOffset ? TimeZoneInfo.ConvertTime(parsed, zone) : parsed;
        return local.ToString(form, CultureInfo.InvariantCulture);
    }
}
