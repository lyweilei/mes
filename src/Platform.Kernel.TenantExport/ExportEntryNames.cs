using System.Text;

namespace Platform.Kernel.TenantExport;

/// <summary>zip 内的条目命名。文件名来自用户上传，必须去掉路径分隔符与控制字符，防止条目逃出目录（zip slip）或产生歧义。</summary>
internal static class ExportEntryNames
{
    private const int MaxFileNameLength = 120;

    public static string Data(string objectCode) => $"data/{Safe(objectCode)}.csv";

    public static string Attachment(string objectCode, Guid id, string fileName) =>
        $"attachments/{Safe(objectCode)}/{id:N}_{Safe(fileName)}";

    /// <summary>只保留字母、数字、点、连字符、下划线与中日韩文字，其余替换为下划线；不允许以点开头；超长截断（保留扩展名）。</summary>
    internal static string Safe(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var current in name)
        {
            builder.Append(char.IsLetterOrDigit(current) || current is '.' or '-' or '_' ? current : '_');
        }

        var cleaned = builder.ToString().TrimStart('.');
        if (cleaned.Length == 0)
        {
            return "_";
        }

        if (cleaned.Length <= MaxFileNameLength)
        {
            return cleaned;
        }

        var extension = Path.GetExtension(cleaned);
        var keep = extension.Length is > 0 and <= 16 ? extension : string.Empty;
        return cleaned[..(MaxFileNameLength - keep.Length)] + keep;
    }
}
