namespace Architecture.Tests;

/// <summary>项目级约束：模块固定 5 个项目、只能引用其他模块的 Contracts、层间引用方向（docs/standards/01 §1 §4）。</summary>
public class ProjectStructureTests
{
    /// <summary>模块内各层允许引用的同模块层。</summary>
    private static readonly Dictionary<string, string[]> _allowedLayerReferences = new(StringComparer.Ordinal)
    {
        ["Contracts"] = [],
        ["Domain"] = ["Contracts"],
        ["Application"] = ["Domain", "Contracts"],
        ["Infrastructure"] = ["Application", "Domain", "Contracts"],
        ["Api"] = ["Application", "Infrastructure", "Contracts"],
    };

    [Fact]
    public void Repository_HasAtLeastOneModule()
    {
        SolutionLayout.ModuleNames.ShouldNotBeEmpty();
    }

    [Theory]
    [MemberData(nameof(SolutionLayout.Modules), MemberType = typeof(SolutionLayout))]
    public void Module_HasExactlyFiveLayerProjects(string module)
    {
        var projects = SolutionLayout.AllSourceProjects()
            .Where(path => SolutionLayout.ModuleLayerOf(path)?.Module == module)
            .Select(SolutionLayout.ProjectName)
            .Order(StringComparer.Ordinal)
            .ToList();

        var expected = SolutionLayout.Layers.Select(layer => $"{module}.{layer}").Order(StringComparer.Ordinal).ToList();

        projects.ShouldBe(expected, $"模块 {module} 必须恰好包含 5 个项目：{string.Join("、", expected)}");
    }

    [Fact]
    public void ModuleProjects_ReferenceOtherModulesOnlyThroughContracts()
    {
        var violations = new List<string>();

        foreach (var project in SolutionLayout.AllSourceProjects())
        {
            var owner = SolutionLayout.ModuleLayerOf(project);
            if (owner is null)
            {
                continue;
            }

            foreach (var reference in SolutionLayout.ProjectReferences(project))
            {
                var target = SolutionLayout.ModuleLayerOf(reference);
                if (target is not null && target.Value.Module != owner.Value.Module && target.Value.Layer != "Contracts")
                {
                    violations.Add($"{SolutionLayout.ProjectName(project)} → {SolutionLayout.ProjectName(reference)}");
                }
            }
        }

        violations.ShouldBeEmpty("模块之间只能引用对方的 *.Contracts（方案 §4.3 规则 1）");
    }

    [Fact]
    public void ModuleProjects_ReferenceOnlyAllowedLayersWithinModule()
    {
        var violations = new List<string>();

        foreach (var project in SolutionLayout.AllSourceProjects())
        {
            var owner = SolutionLayout.ModuleLayerOf(project);
            if (owner is null || !_allowedLayerReferences.TryGetValue(owner.Value.Layer, out var allowed))
            {
                continue;
            }

            foreach (var reference in SolutionLayout.ProjectReferences(project))
            {
                var target = SolutionLayout.ModuleLayerOf(reference);
                if (target is not null && target.Value.Module == owner.Value.Module && !allowed.Contains(target.Value.Layer))
                {
                    violations.Add($"{SolutionLayout.ProjectName(project)} → {SolutionLayout.ProjectName(reference)}");
                }
            }
        }

        violations.ShouldBeEmpty("模块内层间引用方向不符合 docs/standards/01 §4");
    }

    [Fact]
    public void PlatformProjects_DoNotReferenceModules()
    {
        var violations = SolutionLayout.AllSourceProjects()
            .Where(project => SolutionLayout.ModuleLayerOf(project) is null && SolutionLayout.ProjectName(project) != "Platform.Host")
            .SelectMany(project => SolutionLayout.ProjectReferences(project)
                .Where(reference => SolutionLayout.ModuleLayerOf(reference) is not null)
                .Select(reference => $"{SolutionLayout.ProjectName(project)} → {SolutionLayout.ProjectName(reference)}"))
            .ToList();

        violations.ShouldBeEmpty("内核与平台项目不得依赖业务模块；只有宿主负责装配模块");
    }

    [Fact]
    public void WildcardProjectReferences_OnlyInHost()
    {
        var violations = SolutionLayout.AllSourceProjects()
            .Where(project => SolutionLayout.ProjectName(project) != "Platform.Host")
            .Where(project => SolutionLayout.ProjectReferenceIncludes(project).Any(include => include.Contains('*', StringComparison.Ordinal)))
            .Select(SolutionLayout.ProjectName)
            .ToList();

        violations.ShouldBeEmpty("只有宿主可以用通配符引用模块，其他项目必须显式引用（便于架构检查）");
    }
}
