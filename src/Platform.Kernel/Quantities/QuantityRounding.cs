using System.Globalization;

namespace Platform.Kernel.Quantities;

/// <summary>数量取舍规则（PRD F-B01）。存储 / 接口取值 <c>half_up</c> / <c>up</c> / <c>down</c>，显示名资源键 <c>enum.kernel.rounding.{值}</c>。</summary>
public enum RoundingRule
{
    /// <summary>四舍五入：恰在中间时远离零（0.5 → 1，−0.5 → −1）。</summary>
    HalfUp,

    /// <summary>向上保留：保留位数之后只要还有非零数字就进位（远离零）。</summary>
    Up,

    /// <summary>向下保留：直接舍去保留位数之后的数字（趋向零）。</summary>
    Down,
}

/// <summary>
/// 数量的统一舍入实现（方案 §5.1：全系统只有一处舍入，数量计算必须调用它，不得各处自写 <see cref="decimal.Round(decimal, int)"/>）。
/// 数量在存储里是 <c>numeric(18,6)</c>，在接口里是字符串；精度位数 0–6 由计量单位决定。
/// </summary>
public static class QuantityRounding
{
    /// <summary>精度位数的上限（与 <c>numeric(18,6)</c> 一致）。</summary>
    public const int MaxScale = 6;

    public static bool IsValidScale(int scale) => scale is >= 0 and <= MaxScale;

    /// <summary>把 <paramref name="value"/> 按 <paramref name="scale"/> 位小数与 <paramref name="rule"/> 舍入。</summary>
    /// <exception cref="ArgumentOutOfRangeException">位数不在 0–6，或规则未知。</exception>
    public static decimal Round(decimal value, int scale, RoundingRule rule)
    {
        if (!IsValidScale(scale))
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "精度位数必须在 0–6 之间。");
        }

        return rule switch
        {
            RoundingRule.HalfUp => Math.Round(value, scale, MidpointRounding.AwayFromZero),
            RoundingRule.Up => Math.Round(value, scale, MidpointRounding.ToZero) is var truncated && truncated == value
                ? value
                : truncated + (value > 0 ? 1 : -1) * Step(scale),
            RoundingRule.Down => Math.Round(value, scale, MidpointRounding.ToZero),
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, "未知的取舍规则。"),
        };
    }

    /// <summary>字符串形式（接口里的数量）：解析、舍入、再输出不带多余尾零的字符串；无法解析返回 <see langword="null"/>。</summary>
    public static string? Round(string? value, int scale, RoundingRule rule) =>
        decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? (Round(number, scale, rule) / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture) // 除以 1.000… 去掉多余尾零
            : null;

    /// <summary>规则的存储 / 接口取值。</summary>
    public static string ToWire(RoundingRule rule) => rule switch
    {
        RoundingRule.HalfUp => "half_up",
        RoundingRule.Up => "up",
        RoundingRule.Down => "down",
        _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, "未知的取舍规则。"),
    };

    /// <summary>解析存储 / 接口取值；不认识返回 <see langword="null"/>。</summary>
    public static RoundingRule? FromWire(string? value) => value switch
    {
        "half_up" => RoundingRule.HalfUp,
        "up" => RoundingRule.Up,
        "down" => RoundingRule.Down,
        _ => null,
    };

    private static decimal Step(int scale)
    {
        var step = 1m;
        for (var index = 0; index < scale; index++)
        {
            step /= 10m;
        }

        return step;
    }
}
