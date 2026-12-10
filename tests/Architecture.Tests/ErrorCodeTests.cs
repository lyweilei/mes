using System.Reflection;
using System.Text.RegularExpressions;
using BuildingBlocks.Errors;
using Platform.Kernel.Web;

namespace Architecture.Tests;

/// <summary>
/// 错误码登记的一致性（docs/standards/04 §3 §5、05 §4）：代码中声明的每个错误码
/// 唯一、前缀归属正确、在错误码表中登记且状态码一致、在前端资源文件中有 <c>error.&lt;code&gt;</c> 文案。
/// </summary>
public partial class ErrorCodeTests
{
    /// <summary>平台层（非业务模块）可用的错误码前缀（04 §3）。</summary>
    private static readonly string[] _platformPrefixes = ["common", "auth", "tenant", "perm", "kernel", "ops"];

    private static readonly Lazy<IReadOnlyList<DeclaredCode>> _declared = new(FindDeclaredCodes);

    [Fact]
    public void DeclaredCodes_AreFound()
    {
        // 防止反射规则失效后其余检查空跑
        _declared.Value.Select(item => item.Code.Code).ShouldContain(CommonErrors.ServerError.Code);
    }

    [Fact]
    public void DeclaredCodes_AreUnique()
    {
        var duplicates = _declared.Value
            .GroupBy(item => item.Code.Code, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(item => item.Location))}")
            .ToList();

        duplicates.ShouldBeEmpty("错误码不得重复声明");
    }

    [Fact]
    public void DeclaredCodes_UseOwnerPrefix()
    {
        var violations = _declared.Value
            .Where(item => !IsAllowedPrefix(item))
            .Select(item => $"{item.Code.Code}（{item.Location}）")
            .ToList();

        violations.ShouldBeEmpty($"业务模块的错误码以模块名开头；平台层只能用 {string.Join(" / ", _platformPrefixes)}");
    }

    [Fact]
    public void DeclaredCodes_HaveFrontendMessages()
    {
        var catalog = ErrorMessageCatalog.LoadEmbedded();

        var missing = _declared.Value
            .Where(item => !catalog.Contains(item.Code.MessageKey))
            .Select(item => item.Code.MessageKey)
            .ToList();

        missing.ShouldBeEmpty("在 web/packages/shared/locales/zh-CN/<模块>.json 中补充文案");
    }

    [Fact]
    public void DeclaredCodes_AreListedInStandardWithMatchingStatus()
    {
        var table = ReadStandardTable();

        var violations = _declared.Value
            .Select(item => (item.Code, Status: ErrorStatusCodes.ToStatusCode(item.Code.Kind)))
            .Where(item => !table.TryGetValue(item.Code.Code, out var listed) || listed != item.Status)
            .Select(item => table.TryGetValue(item.Code.Code, out var listed)
                ? $"{item.Code.Code}：表中 {listed}，代码中 {item.Status}"
                : $"{item.Code.Code}：未登记")
            .ToList();

        violations.ShouldBeEmpty("在 docs/standards/04 §5 错误码表中登记，状态码与 ErrorKind 一致");
    }

    private static bool IsAllowedPrefix(DeclaredCode item)
    {
        var prefix = item.Code.Code.Split('.')[0];
        var module = item.Module;
        return module is null ? _platformPrefixes.Contains(prefix, StringComparer.Ordinal) : prefix == module;
    }

    private static Dictionary<string, int> ReadStandardTable()
    {
        var path = Directory.EnumerateFiles(Path.Combine(SolutionLayout.RepositoryRoot, "docs", "standards"), "04-*.md").Single();
        return TableRow().Matches(File.ReadAllText(path))
            .ToDictionary(match => match.Groups["code"].Value, match => int.Parse(match.Groups["status"].Value, System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);
    }

    private static List<DeclaredCode> FindDeclaredCodes()
    {
        var moduleOfAssembly = SolutionLayout.AllSourceProjects()
            .ToDictionary(SolutionLayout.ProjectName, project => SolutionLayout.ModuleLayerOf(project)?.Module, StringComparer.Ordinal);

        return [.. SolutionLayout.AllSourceAssemblies()
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(field => field.FieldType == typeof(ErrorCode))
            .Select(field => new DeclaredCode(
                (ErrorCode)field.GetValue(null)!, // 静态只读字段在类型初始化后必有值
                $"{field.DeclaringType!.FullName}.{field.Name}",
                moduleOfAssembly[field.DeclaringType!.Assembly.GetName().Name!] is { } module ? SolutionLayout.SchemaOf(module) : null))];
    }

    [GeneratedRegex(@"^\| `(?<code>[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*)` \| (?<status>\d{3}) \|", RegexOptions.Multiline)]
    private static partial Regex TableRow();

    private sealed record DeclaredCode(ErrorCode Code, string Location, string? Module);
}
