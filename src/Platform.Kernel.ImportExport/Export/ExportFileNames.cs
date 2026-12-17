namespace Platform.Kernel.ImportExport.Export;

/// <summary>下载文件名里不允许出现的字符的处理（导出、导入模板与回执共用）。</summary>
public static class ExportFileNames
{
    private static readonly HashSet<char> _invalid = [.. Path.GetInvalidFileNameChars(), '"', '<', '>', '|', ':', '*', '?', '\\', '/'];

    /// <summary>把不能用于文件名的字符换成下划线。</summary>
    public static string Safe(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return new string([.. title.Select(character => _invalid.Contains(character) ? '_' : character)]);
    }
}
