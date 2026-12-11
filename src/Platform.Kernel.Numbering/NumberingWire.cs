using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Kernel.Numbering;

namespace Platform.Kernel.Numbering;

/// <summary>编码段与编码方式在接口 / 存储中的文本形式（snake_case 枚举值）与内部类型的转换。</summary>
internal static class NumberingWire
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string ModeToWire(NumberingMode mode) => mode switch
    {
        NumberingMode.Auto => "auto",
        NumberingMode.Manual => "manual",
        _ => "auto_editable",
    };

    public static NumberingMode? ModeFromWire(string? value) => value switch
    {
        "auto" => NumberingMode.Auto,
        "manual" => NumberingMode.Manual,
        "auto_editable" => NumberingMode.AutoEditable,
        _ => null,
    };

    public static SegmentDto ToDto(NumberingSegment segment) => new()
    {
        Kind = segment.Kind switch
        {
            NumberingSegmentKind.Prefix => "prefix",
            NumberingSegmentKind.Date => "date",
            NumberingSegmentKind.Category => "category",
            _ => "serial",
        },
        Text = segment.Text,
        DateFormat = segment.DateFormat switch
        {
            NumberingDateFormat.Year => "year",
            NumberingDateFormat.YearMonth => "year_month",
            NumberingDateFormat.YearMonthDay => "year_month_day",
            _ => null,
        },
        CategoryKey = segment.CategoryKey,
        Length = segment.Length,
        Start = segment.Start,
        Reset = segment.Reset switch
        {
            NumberingReset.Never => "never",
            NumberingReset.Daily => "daily",
            NumberingReset.Monthly => "monthly",
            NumberingReset.Yearly => "yearly",
            _ => null,
        },
    };

    /// <summary>文本形式 → 内部类型；无法识别的取值映射为越界的枚举值，交给 <c>NumberFormat.Validate</c> 报字段错误。</summary>
    public static NumberingSegment FromDto(SegmentDto dto) => new()
    {
        Kind = dto.Kind switch
        {
            "prefix" => NumberingSegmentKind.Prefix,
            "date" => NumberingSegmentKind.Date,
            "category" => NumberingSegmentKind.Category,
            "serial" => NumberingSegmentKind.Serial,
            _ => (NumberingSegmentKind)(-1),
        },
        Text = dto.Text,
        DateFormat = dto.DateFormat switch
        {
            null => null,
            "year" => NumberingDateFormat.Year,
            "year_month" => NumberingDateFormat.YearMonth,
            "year_month_day" => NumberingDateFormat.YearMonthDay,
            _ => (NumberingDateFormat)(-1),
        },
        CategoryKey = dto.CategoryKey,
        Length = dto.Length,
        Start = dto.Start,
        Reset = dto.Reset switch
        {
            null => null,
            "never" => NumberingReset.Never,
            "daily" => NumberingReset.Daily,
            "monthly" => NumberingReset.Monthly,
            "yearly" => NumberingReset.Yearly,
            _ => (NumberingReset)(-1),
        },
    };

    public static string Serialize(IEnumerable<NumberingSegment> segments) => JsonSerializer.Serialize(segments.Select(ToDto), _json);

    public static IReadOnlyList<NumberingSegment> Deserialize(string json) =>
        [.. (JsonSerializer.Deserialize<List<SegmentDto>>(json, _json) ?? []).Select(FromDto)];
}

/// <summary>编码段（接口与存储共用）。<c>kind</c>：<c>prefix</c> / <c>date</c> / <c>category</c> / <c>serial</c>。</summary>
public sealed record SegmentDto
{
    public required string Kind { get; init; }

    /// <summary>前缀文字（prefix）：字母、数字、<c>-_./</c>，最长 20。</summary>
    public string? Text { get; init; }

    /// <summary>日期格式（date）：<c>year</c> / <c>year_month</c> / <c>year_month_day</c>。</summary>
    public string? DateFormat { get; init; }

    /// <summary>分类键（category），必须是对象声明的分类。</summary>
    public string? CategoryKey { get; init; }

    /// <summary>流水位数 1–12（serial）。</summary>
    public int? Length { get; init; }

    /// <summary>流水起始值（serial），默认 1。</summary>
    public long? Start { get; init; }

    /// <summary>重置周期（serial）：<c>never</c> / <c>daily</c> / <c>monthly</c> / <c>yearly</c>，默认 <c>never</c>。</summary>
    public string? Reset { get; init; }
}
