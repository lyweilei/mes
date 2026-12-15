using System.Globalization;
using System.Text;
using BuildingBlocks.Errors;
using Platform.Kernel.Formulas;
using Platform.Kernel.Quantities;

namespace Platform.Kernel.Formula;

/// <summary>求值失败（除零、溢出、取值类型不对…）；引擎边界转成 <see cref="AppError"/>。</summary>
internal sealed class FormulaEvaluationException : Exception
{
    public FormulaEvaluationException(ErrorCode code, string detail)
        : base(detail) => Code = code;

    public ErrorCode Code { get; }
}

/// <summary>求值上下文：字段值与时间源（TODAY / NOW 通过 <see cref="TimeProvider"/> 获取）。</summary>
internal sealed class FormulaContext(IReadOnlyDictionary<string, object?> values, TimeProvider time)
{
    public IReadOnlyDictionary<string, object?> Values { get; } = values;

    public TimeProvider Time { get; } = time;
}

internal enum CompareOp
{
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

internal enum DateUnit
{
    Year,
    Month,
    Day,
    Hour,
    Minute,
}

/// <summary>
/// 表达式树调用的运行时函数。空值规则：算术、比较遇到空值得空值；<c>AND</c> / <c>OR</c> / <c>NOT</c> 按三值逻辑；
/// <c>IF</c> 的条件为空按「否」。
/// </summary>
internal static class FormulaRuntime
{
    // ---- 读字段 ----

    public static decimal? ReadNumber(FormulaContext context, string key) => context.Values.GetValueOrDefault(key) switch
    {
        null => null,
        decimal value => value,
        int value => value,
        long value => value,
        short value => value,
        byte value => value,
        uint value => value,
        ulong value => value,
        string text when text.Length == 0 => null,
        string text when decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => throw BadValue(key, "数字"),
    };

    public static string? ReadText(FormulaContext context, string key) => context.Values.GetValueOrDefault(key) switch
    {
        null => null,
        string text => text,
        _ => throw BadValue(key, "文本"),
    };

    public static bool? ReadBoolean(FormulaContext context, string key) => context.Values.GetValueOrDefault(key) switch
    {
        null => null,
        bool value => value,
        _ => throw BadValue(key, "布尔"),
    };

    public static DateOnly? ReadDate(FormulaContext context, string key) => context.Values.GetValueOrDefault(key) switch
    {
        null => null,
        DateOnly value => value,
        DateTime value => DateOnly.FromDateTime(value),
        DateTimeOffset value => DateOnly.FromDateTime(value.DateTime),
        string text when text.Length == 0 => null,
        string text when DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) => parsed,
        _ => throw BadValue(key, "日期"),
    };

    public static DateTimeOffset? ReadDateTime(FormulaContext context, string key) => context.Values.GetValueOrDefault(key) switch
    {
        null => null,
        DateTimeOffset value => value,
        DateTime value => new DateTimeOffset(value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value),
        string text when text.Length == 0 => null,
        string text when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) => parsed,
        _ => throw BadValue(key, "日期时间"),
    };

    private static FormulaEvaluationException BadValue(string key, string expected) =>
        new(FormulaErrors.EvaluationFailed, $"字段 [{key}] 的值不是{expected}");

    // ---- 数字 ----

    public static decimal? Add(decimal? left, decimal? right) => left.HasValue && right.HasValue ? left.Value + right.Value : null;

    public static decimal? Subtract(decimal? left, decimal? right) => left.HasValue && right.HasValue ? left.Value - right.Value : null;

    public static decimal? Multiply(decimal? left, decimal? right) => left.HasValue && right.HasValue ? left.Value * right.Value : null;

    public static decimal? Divide(decimal? left, decimal? right)
    {
        if (!left.HasValue || !right.HasValue)
        {
            return null;
        }

        return right.Value == 0m
            ? throw new FormulaEvaluationException(FormulaErrors.DivisionByZero, "除数为 0")
            : left.Value / right.Value;
    }

    public static decimal? Modulo(decimal? left, decimal? right)
    {
        if (!left.HasValue || !right.HasValue)
        {
            return null;
        }

        return right.Value == 0m
            ? throw new FormulaEvaluationException(FormulaErrors.DivisionByZero, "除数为 0")
            : left.Value % right.Value;
    }

    public static decimal? Negate(decimal? value) => value.HasValue ? -value.Value : null;

    public static decimal? Abs(decimal? value) => value.HasValue ? Math.Abs(value.Value) : null;

    public static decimal? Floor(decimal? value) => value.HasValue ? Math.Floor(value.Value) : null;

    public static decimal? Ceiling(decimal? value) => value.HasValue ? Math.Ceiling(value.Value) : null;

    /// <summary>舍入统一调用内核 <see cref="QuantityRounding"/>（方案 §5.1），位数 0–6。</summary>
    public static decimal? Round(decimal? value, decimal? scale, RoundingRule rule)
    {
        if (!value.HasValue || !scale.HasValue)
        {
            return null;
        }

        var digits = ToWhole(scale.Value, "舍入位数");
        return QuantityRounding.IsValidScale(digits)
            ? QuantityRounding.Round(value.Value, digits, rule)
            : throw new FormulaEvaluationException(FormulaErrors.EvaluationFailed, "舍入位数必须在 0–6 之间");
    }

    public static decimal? Min(decimal?[] values) => values.Where(item => item.HasValue).Min();

    public static decimal? Max(decimal?[] values) => values.Where(item => item.HasValue).Max();

    /// <summary>结果为整数字段：四舍五入到整数（同样走内核舍入）。</summary>
    public static long? ToInteger(decimal? value) => value.HasValue
        ? checked((long)QuantityRounding.Round(value.Value, 0, RoundingRule.HalfUp))
        : null;

    // ---- 比较与逻辑 ----

    public static bool? Compare<T>(T? left, T? right, CompareOp op)
        where T : struct, IComparable<T> =>
        left.HasValue && right.HasValue ? Apply(left.Value.CompareTo(right.Value), op) : null;

    public static bool? CompareText(string? left, string? right, CompareOp op) =>
        left is not null && right is not null ? Apply(string.CompareOrdinal(left, right), op) : null;

    private static bool Apply(int comparison, CompareOp op) => op switch
    {
        CompareOp.Equal => comparison == 0,
        CompareOp.NotEqual => comparison != 0,
        CompareOp.Less => comparison < 0,
        CompareOp.LessOrEqual => comparison <= 0,
        CompareOp.Greater => comparison > 0,
        _ => comparison >= 0,
    };

    public static bool? And(bool?[] values)
    {
        var unknown = false;
        foreach (var value in values)
        {
            if (value == false)
            {
                return false;
            }

            unknown |= value is null;
        }

        return unknown ? null : true;
    }

    public static bool? Or(bool?[] values)
    {
        var unknown = false;
        foreach (var value in values)
        {
            if (value == true)
            {
                return true;
            }

            unknown |= value is null;
        }

        return unknown ? null : false;
    }

    public static bool? Not(bool? value) => value.HasValue ? !value.Value : null;

    // ---- 文本 ----

    public static string Concat(string?[] parts) => string.Concat(parts);

    public static string? ToText(decimal? value) => value?.ToString("0.############################", CultureInfo.InvariantCulture);

    public static string? ToText(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? ToText(DateTimeOffset? value) => value?.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    public static decimal? Length(string? text) => text is null ? null : text.EnumerateRunes().Count();

    public static string? Upper(string? text) => text?.ToUpperInvariant();

    public static string? Lower(string? text) => text?.ToLowerInvariant();

    public static string? Trim(string? text) => text?.Trim();

    public static string? Left(string? text, decimal? count)
    {
        if (text is null || !count.HasValue)
        {
            return null;
        }

        var take = ToWhole(count.Value, "字数");
        return Slice(text, take, fromEnd: false);
    }

    public static string? Right(string? text, decimal? count)
    {
        if (text is null || !count.HasValue)
        {
            return null;
        }

        var take = ToWhole(count.Value, "字数");
        return Slice(text, take, fromEnd: true);
    }

    private static string Slice(string text, int take, bool fromEnd)
    {
        if (take < 0)
        {
            throw new FormulaEvaluationException(FormulaErrors.EvaluationFailed, "字数不能为负");
        }

        var runes = text.EnumerateRunes().ToArray();
        var selected = fromEnd ? runes.Skip(Math.Max(0, runes.Length - take)) : runes.Take(take);
        var builder = new StringBuilder();
        foreach (var rune in selected)
        {
            builder.Append(rune.ToString());
        }

        return builder.ToString();
    }

    // ---- 日期 ----

    public static DateOnly? Today(FormulaContext context) => DateOnly.FromDateTime(context.Time.GetLocalNow().DateTime);

    public static DateTimeOffset? Now(FormulaContext context) => context.Time.GetLocalNow();

    public static DateOnly? MakeDate(decimal? year, decimal? month, decimal? day)
    {
        if (!year.HasValue || !month.HasValue || !day.HasValue)
        {
            return null;
        }

        var (y, m, d) = (ToWhole(year.Value, "年"), ToWhole(month.Value, "月"), ToWhole(day.Value, "日"));
        return y is >= 1 and <= 9999 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m)
            ? new DateOnly(y, m, d)
            : throw new FormulaEvaluationException(FormulaErrors.EvaluationFailed, "不是有效的日期");
    }

    public static DateOnly? AddDate(DateOnly? value, decimal? amount, DateUnit unit)
    {
        if (!value.HasValue || !amount.HasValue)
        {
            return null;
        }

        var n = ToWhole(amount.Value, "增量");
        return unit switch
        {
            DateUnit.Day => value.Value.AddDays(n),
            DateUnit.Month => value.Value.AddMonths(n),
            _ => value.Value.AddYears(n),
        };
    }

    public static DateTimeOffset? AddDateTime(DateTimeOffset? value, decimal? amount, DateUnit unit)
    {
        if (!value.HasValue || !amount.HasValue)
        {
            return null;
        }

        var n = ToWhole(amount.Value, "增量");
        return unit switch
        {
            DateUnit.Minute => value.Value.AddMinutes(n),
            DateUnit.Hour => value.Value.AddHours(n),
            DateUnit.Day => value.Value.AddDays(n),
            DateUnit.Month => value.Value.AddMonths(n),
            _ => value.Value.AddYears(n),
        };
    }

    /// <summary>从 <paramref name="start"/> 到 <paramref name="end"/> 的整单位数（截断，end 早于 start 为负）。</summary>
    public static decimal? DiffDate(DateOnly? start, DateOnly? end, DateUnit unit) =>
        start.HasValue && end.HasValue
            ? unit switch
            {
                DateUnit.Day => end.Value.DayNumber - start.Value.DayNumber,
                DateUnit.Month => WholeMonths(start.Value, end.Value),
                _ => WholeMonths(start.Value, end.Value) / 12,
            }
            : null;

    public static decimal? DiffDateTime(DateTimeOffset? start, DateTimeOffset? end, DateUnit unit)
    {
        if (!start.HasValue || !end.HasValue)
        {
            return null;
        }

        var span = end.Value - start.Value;
        return unit switch
        {
            DateUnit.Minute => span.Ticks / TimeSpan.TicksPerMinute,
            DateUnit.Hour => span.Ticks / TimeSpan.TicksPerHour,
            DateUnit.Day => span.Ticks / TimeSpan.TicksPerDay,
            DateUnit.Month => WholeMonths(start.Value.UtcDateTime, end.Value.UtcDateTime),
            _ => WholeMonths(start.Value.UtcDateTime, end.Value.UtcDateTime) / 12,
        };
    }

    private static int WholeMonths(DateTime start, DateTime end)
    {
        var months = ((end.Year - start.Year) * 12) + (end.Month - start.Month);
        var endRest = (end.Day, end.TimeOfDay);
        var startRest = (start.Day, start.TimeOfDay);
        if (months > 0 && endRest.CompareTo(startRest) < 0)
        {
            months--;
        }
        else if (months < 0 && endRest.CompareTo(startRest) > 0)
        {
            months++;
        }

        return months;
    }

    private static int WholeMonths(DateOnly start, DateOnly end)
    {
        var months = ((end.Year - start.Year) * 12) + (end.Month - start.Month);
        if (months > 0 && end.Day < start.Day)
        {
            months--;
        }
        else if (months < 0 && end.Day > start.Day)
        {
            months++;
        }

        return months;
    }

    public static decimal? YearOf(DateOnly? value) => value?.Year;

    public static decimal? MonthOf(DateOnly? value) => value?.Month;

    public static decimal? DayOf(DateOnly? value) => value?.Day;

    public static decimal? YearOf(DateTimeOffset? value) => value?.Year;

    public static decimal? MonthOf(DateTimeOffset? value) => value?.Month;

    public static decimal? DayOf(DateTimeOffset? value) => value?.Day;

    private static int ToWhole(decimal value, string name) =>
        value == Math.Truncate(value) && value is >= int.MinValue and <= int.MaxValue
            ? (int)value
            : throw new FormulaEvaluationException(FormulaErrors.EvaluationFailed, $"{name}必须是整数");
}
