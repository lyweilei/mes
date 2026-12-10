using System.Text.Json;

namespace Platform.Kernel.Web;

/// <summary>
/// 后端需要渲染的资源文案（docs/standards/05 §4）：错误文案、导出表头（<c>field.*</c>）、预置枚举（<c>enum.*</c>）、通用值（<c>common.value.*</c>）。
/// 以前端资源文件为准，嵌入本程序集，不另存一份（ADR 0007、ADR 0016）。Singleton。
/// </summary>
public sealed class LocaleResources
{
    /// <summary>当前只有简体中文（docs/standards/05）。</summary>
    public const string Locale = "zh-CN";

    private const string ResourcePrefix = "locales." + Locale + ".";

    private readonly Dictionary<string, string> _texts;

    public LocaleResources(IReadOnlyDictionary<string, string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        _texts = new Dictionary<string, string>(texts, StringComparer.Ordinal);
    }

    /// <summary>全部资源键。</summary>
    public IReadOnlyCollection<string> Keys => _texts.Keys;

    /// <summary>从嵌入的前端资源文件加载全部键。</summary>
    public static LocaleResources LoadEmbedded() => new(ReadEmbedded(static _ => true));

    /// <summary>取文案；键不存在时返回 <see langword="null"/>。</summary>
    public string? Find(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _texts.GetValueOrDefault(key);
    }

    /// <summary>取文案；键不存在时返回键本身（与前端 vue-i18n 缺键时的表现一致）。</summary>
    public string Text(string key) => Find(key) ?? key;

    /// <summary>读取嵌入的资源文件中满足条件的键；同一个键在多个文件中定义时抛出异常。</summary>
    internal static Dictionary<string, string> ReadEmbedded(Func<string, bool> keyFilter)
    {
        var assembly = typeof(LocaleResources).Assembly;
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"无法读取嵌入资源 {name}。");
            using var document = JsonDocument.Parse(stream);
            foreach (var property in document.RootElement.EnumerateObject().Where(property => keyFilter(property.Name)))
            {
                if (!texts.TryAdd(property.Name, property.Value.GetString() ?? string.Empty))
                {
                    throw new InvalidOperationException($"资源键 {property.Name} 重复定义（{name}）。");
                }
            }
        }

        return texts;
    }
}
