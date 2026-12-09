using System.Text.RegularExpressions;

namespace Architecture.Tests;

/// <summary>
/// 禁止跨模块 JOIN、禁止跨 schema 外键（方案 §4.3 规则 3、docs/standards/06 §1）。
/// 模块源码（含手写 SQL、EF 配置与迁移）中只允许出现本模块的 schema。
/// </summary>
public partial class CrossSchemaSqlTests
{
    private static readonly string[] _scannedExtensions = [".cs", ".sql"];

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void ModuleSources_ReferenceOnlyOwnSchema(string module)
    {
        var ownSchema = SolutionLayout.SchemaOf(module);
        var foreignSchemas = SolutionLayout.ModuleNames
            .Select(SolutionLayout.SchemaOf)
            .Concat(SolutionLayout.PlatformSchemas)
            .Where(schema => schema != ownSchema)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var pattern = new Regex(
            $@"(?<![\w.])""?({string.Join('|', foreignSchemas.Select(Regex.Escape))})""?\.""?[a-z_][a-z0-9_]*",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

        var violations = new List<string>();
        var moduleDirectory = Path.Combine(SolutionLayout.ModulesRoot, module);
        foreach (var file in Directory.EnumerateFiles(moduleDirectory, "*", SearchOption.AllDirectories)
                     .Where(path => _scannedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                     .Where(path => !IsBuildOutput(path)))
        {
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                var line = StripLineComment(lines[index]);
                foreach (Match match in pattern.Matches(line))
                {
                    violations.Add($"{Path.GetRelativePath(SolutionLayout.RepositoryRoot, file)}:{index + 1} {match.Value}");
                }
            }
        }

        violations.ShouldBeEmpty($"模块 {module} 只能访问自己的 schema '{ownSchema}'；跨模块读请走对方 Contracts 查询接口");
    }

    [Fact]
    public void Pattern_DetectsQualifiedForeignTable()
    {
        var pattern = new Regex(@"(?<![\w.])""?(kernel)""?\.""?[a-z_][a-z0-9_]*");

        pattern.IsMatch("SELECT * FROM basedata.material m JOIN kernel.field_definition f ON true").ShouldBeTrue();
        pattern.IsMatch("JOIN \"kernel\".\"field_definition\"").ShouldBeTrue();
        pattern.IsMatch("using Platform.Kernel.Modularity;").ShouldBeFalse();
        pattern.IsMatch("var kernelValue = x.kernel;").ShouldBeFalse();
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static string StripLineComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("--", StringComparison.Ordinal) || trimmed.StartsWith('*')
            ? string.Empty
            : line;
    }
}
