using System.Text.RegularExpressions;

namespace Platform.Kernel.Printing;

/// <summary>文本模板里的 <c>{{字段键}}</c> 占位符。<c>{{page}}</c> 与 <c>{{pages}}</c> 是页码与本单据总页数，由渲染器处理。</summary>
internal static partial class PrintText
{
    public const string PageToken = "page";
    public const string PagesToken = "pages";

    /// <summary>拆成文字与占位符片段（保持顺序）。</summary>
    public static IReadOnlyList<PrintTextPart> Parse(string template)
    {
        ArgumentNullException.ThrowIfNull(template);

        var parts = new List<PrintTextPart>();
        var last = 0;
        foreach (var match in Placeholder().EnumerateMatches(template))
        {
            if (match.Index > last)
            {
                parts.Add(new PrintTextPart(template[last..match.Index], IsKey: false));
            }

            parts.Add(new PrintTextPart(template.Substring(match.Index + 2, match.Length - 4).Trim(), IsKey: true));
            last = match.Index + match.Length;
        }

        if (last < template.Length)
        {
            parts.Add(new PrintTextPart(template[last..], IsKey: false));
        }

        return parts;
    }

    /// <summary>用记录值替换占位符；值不存在按空处理，<c>page</c> / <c>pages</c> 保留原样交给渲染器。</summary>
    public static string Resolve(string template, IReadOnlyDictionary<string, string?> values) =>
        string.Concat(Parse(template).Select(part => !part.IsKey ? part.Text : values.TryGetValue(part.Text, out var value) ? value ?? "" : ""));

    /// <summary>模板里引用的全部字段键（不含页码）。</summary>
    public static IEnumerable<string> Keys(string template) =>
        Parse(template).Where(part => part.IsKey && part.Text is not (PageToken or PagesToken)).Select(part => part.Text);

    [GeneratedRegex("\\{\\{[^{}]{1,80}\\}\\}", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex Placeholder();
}

internal readonly record struct PrintTextPart(string Text, bool IsKey);
