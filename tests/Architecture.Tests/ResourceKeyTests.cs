using System.Text.Json;
using Platform.Kernel.Modularity;

namespace Architecture.Tests;

/// <summary>模块声明的可扩展业务对象，其预置字段的显示名资源键（<c>field.{对象}.{键的蛇形}</c>，ADR 0009 #3）都在前端资源文件中（docs/standards/05）。</summary>
public class ResourceKeyTests
{
    private static readonly Lazy<HashSet<string>> _keys = new(LoadKeys);

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void SystemFields_HaveFieldLabels(string module)
    {
        var instance = (IAppModule)Activator.CreateInstance(SolutionLayout.LoadAssembly($"{module}.Api").GetExportedTypes()
            .Single(type => type is { IsClass: true, IsAbstract: false } && typeof(IAppModule).IsAssignableFrom(type)))!; // 公开无参构造函数由 AppModuleCatalog 约定保证

        var missing = instance.BusinessObjects
            .SelectMany(businessObject => businessObject.SystemFields.Select(businessObject.FieldLabelKey))
            .Where(key => !_keys.Value.Contains(key))
            .ToList();

        missing.ShouldBeEmpty($"在 web/packages/shared/locales/zh-CN/{instance.Code}.json 中补充预置字段显示名");
    }

    private static HashSet<string> LoadKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var directory = Path.Combine(SolutionLayout.RepositoryRoot, "web", "packages", "shared", "locales", "zh-CN");
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            keys.UnionWith(document.RootElement.EnumerateObject().Select(property => property.Name));
        }

        return keys;
    }
}
