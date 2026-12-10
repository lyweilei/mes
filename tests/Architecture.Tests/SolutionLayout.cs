using System.Reflection;
using System.Xml.Linq;

namespace Architecture.Tests;

/// <summary>按目录约定读取仓库结构：<c>src/Modules/&lt;模块&gt;/&lt;模块&gt;.&lt;层&gt;/</c>。</summary>
internal static class SolutionLayout
{
    public static readonly string[] Layers = ["Contracts", "Domain", "Application", "Infrastructure", "Api"];

    /// <summary>非业务模块拥有的 schema：模块 SQL 一律不得引用。</summary>
    public static readonly string[] PlatformSchemas = ["platform", "kernel", "cap", "hangfire", "public"];

    private static readonly Lazy<string> _repositoryRoot = new(FindRepositoryRoot);

    public static string RepositoryRoot => _repositoryRoot.Value;

    public static string SourceRoot => Path.Combine(RepositoryRoot, "src");

    public static string ModulesRoot => Path.Combine(SourceRoot, "Modules");

    public static IReadOnlyList<string> ModuleNames =>
        Directory.Exists(ModulesRoot)
            ? [.. Directory.EnumerateDirectories(ModulesRoot).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)]
            : [];

    /// <summary>模块代码 = schema 名 = 模块目录名小写。</summary>
    public static string SchemaOf(string moduleName) => moduleName.ToLowerInvariant();

    public static IEnumerable<string> AllSourceProjects() =>
        Directory.EnumerateFiles(SourceRoot, "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal);

    public static string ProjectName(string projectPath) => Path.GetFileNameWithoutExtension(projectPath);

    /// <summary>项目所属模块与层；不属于业务模块时返回 null。</summary>
    public static (string Module, string Layer)? ModuleLayerOf(string projectPath)
    {
        var relative = Path.GetRelativePath(ModulesRoot, projectPath);
        if (relative.StartsWith("..", StringComparison.Ordinal))
        {
            return null;
        }

        var module = relative.Split(Path.DirectorySeparatorChar)[0];
        var name = ProjectName(projectPath);
        var layer = name.StartsWith(module + ".", StringComparison.Ordinal) ? name[(module.Length + 1)..] : name;
        return (module, layer);
    }

    public static IReadOnlyList<string> ProjectReferenceIncludes(string projectPath) =>
        [.. XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>()];

    /// <summary>项目引用的绝对路径（不展开通配符；通配符只允许出现在宿主中，见架构测试）。</summary>
    public static IReadOnlyList<string> ProjectReferences(string projectPath)
    {
        var directory = Path.GetDirectoryName(projectPath)!;
        return [.. ProjectReferenceIncludes(projectPath)
            .Where(include => !include.Contains('*', StringComparison.Ordinal))
            .Select(include => Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar))))];
    }

    public static Assembly LoadAssembly(string projectName) => Assembly.Load(new AssemblyName(projectName));

    public static IReadOnlyList<Assembly> AllSourceAssemblies() =>
        [.. AllSourceProjects().Select(ProjectName).Select(LoadAssembly)];

    public static TheoryData<string> Modules()
    {
        var data = new TheoryData<string>();
        foreach (var module in ModuleNames)
        {
            data.Add(module);
        }

        return data;
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Mes.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("找不到仓库根目录（Mes.slnx）。");
    }
}
