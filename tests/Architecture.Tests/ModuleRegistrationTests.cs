using Platform.Kernel.Modularity;

namespace Architecture.Tests;

/// <summary>每个模块在自己的 Api 项目中恰好实现一个 <see cref="IAppModule"/>，且模块代码与 schema 名一致。</summary>
public class ModuleRegistrationTests
{
    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void ModuleApi_DeclaresExactlyOneAppModuleWithMatchingCode(string module)
    {
        var moduleTypes = SolutionLayout.LoadAssembly($"{module}.Api").GetExportedTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IAppModule).IsAssignableFrom(type))
            .ToList();

        var moduleType = moduleTypes.ShouldHaveSingleItem($"{module}.Api 必须恰好有一个公开的 IAppModule 实现");
        var instance = (IAppModule)Activator.CreateInstance(moduleType)!; // 公开无参构造函数由 AppModuleCatalog 约定保证

        instance.Code.ShouldBe(SolutionLayout.SchemaOf(module), "模块代码同时是 schema 名，必须等于模块目录名的小写");
    }

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void ModuleInternalLayers_DoNotImplementAppModule(string module)
    {
        var offenders = SolutionLayout.Layers
            .Where(layer => layer != "Api")
            .SelectMany(layer => SolutionLayout.LoadAssembly($"{module}.{layer}").GetTypes())
            .Where(type => typeof(IAppModule).IsAssignableFrom(type))
            .Select(type => type.FullName)
            .ToList();

        offenders.ShouldBeEmpty("IAppModule 只能在 *.Api 项目中实现");
    }

    [Fact]
    public void AllModules_FormValidCatalog()
    {
        var assemblies = SolutionLayout.ModuleNames.Select(module => SolutionLayout.LoadAssembly($"{module}.Api"));

        Should.NotThrow(() => AppModuleCatalog.FromAssemblies(assemblies));
    }
}
