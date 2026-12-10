using System.Reflection;
using NetArchTest.Rules;

namespace Architecture.Tests;

/// <summary>类型级约束：编译后的代码不得依赖其他模块的内部实现，领域层不得依赖基础设施（方案 §4.3）。</summary>
public class ModuleDependencyTests
{
    private static readonly string[] _infrastructureNamespaces =
    [
        "Microsoft.EntityFrameworkCore",
        "Dapper",
        "Npgsql",
        "Microsoft.AspNetCore",
        "StackExchange.Redis",
        "DotNetCore.CAP",
        "Hangfire",
    ];

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void ModuleTypes_DoNotDependOnOtherModulesInternals(string module)
    {
        // 规则 1：只能引用对方 Contracts；规则 2、3：跨模块写只能发集成事件、跨模块读只能走 Contracts 查询接口——
        // 不依赖对方 Application / Domain / Infrastructure / Api，就调用不到对方的应用服务与仓储。
        var forbidden = SolutionLayout.ModuleNames
            .Where(other => other != module)
            .SelectMany(other => SolutionLayout.Layers.Where(layer => layer != "Contracts").Select(layer => $"{other}.{layer}"))
            .ToArray();

        if (forbidden.Length == 0)
        {
            return;
        }

        var result = Types.InAssemblies(ModuleAssemblies(module))
            .ShouldNot()
            .HaveDependencyOnAny(forbidden)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result, $"模块 {module} 依赖了其他模块的内部实现"));
    }

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void Domain_DoesNotDependOnInfrastructure(string module)
    {
        var result = Types.InAssembly(SolutionLayout.LoadAssembly($"{module}.Domain"))
            .ShouldNot()
            .HaveDependencyOnAny(_infrastructureNamespaces)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result, $"{module}.Domain 不得依赖 EF Core、Dapper、HTTP 等基础设施"));
    }

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void Contracts_DoesNotDependOnOwnModuleLayers(string module)
    {
        var result = Types.InAssembly(SolutionLayout.LoadAssembly($"{module}.Contracts"))
            .ShouldNot()
            .HaveDependencyOnAny([.. SolutionLayout.Layers.Where(layer => layer != "Contracts").Select(layer => $"{module}.{layer}")])
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result, $"{module}.Contracts 不得引用本模块其他层"));
    }

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void ModuleTypes_DoNotInitializeTenantContext(string module)
    {
        // 租户只能来自令牌（T5）：设定租户上下文是内核与平台代码（令牌中间件、作业基类、租户开通）的职责
        var result = Types.InAssemblies(ModuleAssemblies(module))
            .ShouldNot()
            .HaveDependencyOnAny("Platform.Kernel.MultiTenancy.ITenantContextInitializer", "Platform.Kernel.MultiTenancy.TenantContext")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result, $"模块 {module} 不得设定租户上下文，只能注入 ITenantContext 读取"));
    }

    [Fact]
    public void KernelAndPlatform_DoNotDependOnModules()
    {
        var moduleNamespaces = SolutionLayout.ModuleNames.Select(module => module + ".").ToArray();
        var platformAssemblies = SolutionLayout.AllSourceProjects()
            .Where(project => SolutionLayout.ModuleLayerOf(project) is null)
            .Select(SolutionLayout.ProjectName)
            .Where(name => name != "Platform.Host")
            .Select(SolutionLayout.LoadAssembly);

        var result = Types.InAssemblies(platformAssemblies)
            .ShouldNot()
            .HaveDependencyOnAny(moduleNamespaces)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result, "内核与平台代码不得依赖业务模块"));
    }

    private static IEnumerable<Assembly> ModuleAssemblies(string module) =>
        SolutionLayout.Layers.Select(layer => SolutionLayout.LoadAssembly($"{module}.{layer}"));

    private static string Describe(NetArchTest.Rules.TestResult result, string message) =>
        result.IsSuccessful
            ? message
            : $"{message}：{string.Join("、", result.FailingTypeNames ?? [])}";
}
