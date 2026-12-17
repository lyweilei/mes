using System.Globalization;
using BuildingBlocks.Errors;
using Platform.Kernel.Web;

namespace Platform.Kernel.ImportExport.Import;

/// <summary>回执里的错误文案：把错误码 / 校验键 / 占位符参数渲染成中文（资源文件嵌入后端，ADR 0007）。</summary>
internal sealed class ImportMessages(LocaleResources texts)
{
    /// <summary>多条错误之间的分隔符。</summary>
    public const string Separator = "；";

    /// <summary>取资源文案并代入 <c>{名称}</c> 占位符。</summary>
    public string Format(string key, IReadOnlyDictionary<string, object?>? args = null)
    {
        var text = texts.Text(key);
        if (args is null)
        {
            return text;
        }

        foreach (var (name, value) in args)
        {
            text = text.Replace("{" + name + "}", System.Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>用名值对代入占位符的便捷写法。</summary>
    public string Format(string key, params (string Name, object? Value)[] args) =>
        Format(key, args.ToDictionary(arg => arg.Name, arg => arg.Value, StringComparer.Ordinal));

    /// <summary>字段错误：「字段显示名：原因」。</summary>
    public string Describe(FieldError error, Func<string, string> fieldLabel)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(fieldLabel);
        return $"{fieldLabel(error.Field)}：{Format(error.MessageKey, error.Args)}";
    }

    /// <summary>业务错误：有字段错误时逐条列出，否则是错误码对应的文案。</summary>
    public IEnumerable<string> Describe(AppError error, Func<string, string> fieldLabel)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(fieldLabel);

        if (error.FieldErrors.Count > 0)
        {
            return error.FieldErrors.Select(field => Describe(field, fieldLabel));
        }

        return [Format(error.Code.MessageKey, error.Args)];
    }
}
