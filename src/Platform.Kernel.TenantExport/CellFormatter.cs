using System.Globalization;
using System.Text.Json;

namespace Platform.Kernel.TenantExport;

/// <summary>把数据库读到的值转成 CSV 单元格文本：与区域无关，时间用 ISO 8601，数量保持十进制文本（不经双精度，不舍入）。</summary>
internal static class CellFormatter
{
    public static string Format(object? value) => value switch
    {
        null or DBNull => string.Empty,
        string text => text,
        bool flag => flag ? "true" : "false",
        DateTimeOffset moment => moment.ToString("O", CultureInfo.InvariantCulture),
        DateTime moment => moment.ToString("O", CultureInfo.InvariantCulture),
        byte[] bytes => Convert.ToBase64String(bytes),
        Array items => JsonSerializer.Serialize(items),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };
}
