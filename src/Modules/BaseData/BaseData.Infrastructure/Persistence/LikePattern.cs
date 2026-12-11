namespace BaseData.Infrastructure.Persistence;

/// <summary>候选项关键字的 <c>ILIKE</c> 模式：包含匹配，关键字里的通配符按字面处理。</summary>
internal static class LikePattern
{
    public const string Escape = "\\";

    public static string? For(string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return null;
        }

        var escaped = keyword.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
        return $"%{escaped}%";
    }
}
