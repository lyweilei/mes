using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Platform.Kernel.Web;

/// <summary>
/// 错误文案目录：从前端资源文件（嵌入本程序集）读取 <c>error.*</c> 键，用于渲染 ProblemDetails 的 <c>title</c>
/// （docs/standards/04 §2：中文文案的后端渲染结果，供日志、调试与非前端调用方使用；前端只按 <c>code</c> 取文案）。
/// </summary>
public sealed class ErrorMessageCatalog
{
    /// <summary>文案目录所在的语言。当前只有简体中文（docs/standards/05）。</summary>
    public const string Locale = "zh-CN";

    private const string ResourcePrefix = "locales." + Locale + ".";

    private readonly Dictionary<string, string> _messages;

    public ErrorMessageCatalog(IReadOnlyDictionary<string, string> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        _messages = new Dictionary<string, string>(messages, StringComparer.Ordinal);
    }

    /// <summary>全部 <c>error.*</c> 键。</summary>
    public IReadOnlyCollection<string> Keys => _messages.Keys;

    /// <summary>从嵌入的前端资源文件加载。</summary>
    public static ErrorMessageCatalog LoadEmbedded()
    {
        var assembly = typeof(ErrorMessageCatalog).Assembly;
        var messages = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"无法读取嵌入资源 {name}。");
            using var document = JsonDocument.Parse(stream);
            foreach (var property in document.RootElement.EnumerateObject().Where(property => property.Name.StartsWith("error.", StringComparison.Ordinal)))
            {
                if (!messages.TryAdd(property.Name, property.Value.GetString() ?? string.Empty))
                {
                    throw new InvalidOperationException($"资源键 {property.Name} 重复定义（{name}）。");
                }
            }
        }

        return new ErrorMessageCatalog(messages);
    }

    public bool Contains(string messageKey) => _messages.ContainsKey(messageKey);

    /// <summary>
    /// 渲染文案：用 <paramref name="args"/> 替换具名占位符 <c>{name}</c>（docs/standards/05 §3）。
    /// 键不存在时返回 <paramref name="messageKey"/> 本身；没有对应参数的占位符原样保留。
    /// </summary>
    public string Render(string messageKey, IReadOnlyDictionary<string, object?>? args)
    {
        ArgumentNullException.ThrowIfNull(messageKey);
        if (!_messages.TryGetValue(messageKey, out var template))
        {
            return messageKey;
        }

        if (args is null || args.Count == 0 || !template.Contains('{', StringComparison.Ordinal))
        {
            return template;
        }

        var builder = new StringBuilder(template.Length + 16);
        var index = 0;
        while (index < template.Length)
        {
            var open = template.IndexOf('{', index);
            var close = open < 0 ? -1 : template.IndexOf('}', open + 1);
            if (open < 0 || close < 0)
            {
                builder.Append(template, index, template.Length - index);
                break;
            }

            builder.Append(template, index, open - index);
            var name = template[(open + 1)..close].Trim();
            if (args.TryGetValue(name, out var value))
            {
                builder.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append(template, open, close - open + 1);
            }

            index = close + 1;
        }

        return builder.ToString();
    }
}
