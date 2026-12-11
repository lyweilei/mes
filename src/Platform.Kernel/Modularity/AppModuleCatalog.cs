using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyModel;

namespace Platform.Kernel.Modularity;

/// <summary>
/// 已装配的业务模块清单。启动时从程序集中发现 <see cref="IAppModule"/> 实现并校验模块声明，
/// 声明有误（代码重复、权限项不带模块前缀等）时启动失败，而不是带病运行。
/// </summary>
public sealed partial class AppModuleCatalog
{
    private AppModuleCatalog(IReadOnlyList<IAppModule> modules) => Modules = modules;

    /// <summary>按模块代码排序的模块列表。</summary>
    public IReadOnlyList<IAppModule> Modules { get; }

    /// <summary>扫描当前应用依赖图中的全部项目程序集（宿主通过项目引用纳入的模块）。</summary>
    public static AppModuleCatalog FromDependencyContext(DependencyContext? dependencyContext = null)
    {
        var context = dependencyContext ?? DependencyContext.Default
            ?? throw new InvalidOperationException("无法读取应用依赖图（.deps.json），不能发现业务模块。");

        var assemblies = context.RuntimeLibraries
            .Where(library => library.Type == "project")
            .Select(library => Assembly.Load(new AssemblyName(library.Name)));

        return FromAssemblies(assemblies);
    }

    /// <summary>扫描指定程序集。</summary>
    public static AppModuleCatalog FromAssemblies(IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        var modules = assemblies
            .Distinct()
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IAppModule).IsAssignableFrom(type))
            .Select(CreateModule)
            .ToList();

        return FromModules(modules);
    }

    /// <summary>直接由模块实例构建（测试用）。</summary>
    public static AppModuleCatalog FromModules(IEnumerable<IAppModule> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        var ordered = modules.OrderBy(module => module.Code, StringComparer.Ordinal).ToList();
        Validate(ordered);
        return new AppModuleCatalog(ordered);
    }

    private static IAppModule CreateModule(Type type)
    {
        if (type.GetConstructor(Type.EmptyTypes) is null)
        {
            throw new InvalidOperationException($"模块 {type.FullName} 必须有公开的无参构造函数。");
        }

        return (IAppModule)Activator.CreateInstance(type)!; // 已确认存在公开无参构造函数，不会返回 null
    }

    private static void Validate(IReadOnlyList<IAppModule> modules)
    {
        var errors = new List<string>();

        foreach (var duplicate in modules.GroupBy(module => module.Code).Where(group => group.Count() > 1))
        {
            errors.Add($"模块代码 '{duplicate.Key}' 重复：{string.Join("、", duplicate.Select(module => module.GetType().FullName))}");
        }

        foreach (var module in modules)
        {
            if (!ModuleCodePattern().IsMatch(module.Code))
            {
                errors.Add($"模块 {module.GetType().FullName} 的代码 '{module.Code}' 不合法：只能是小写字母开头的小写字母与数字。");
                continue;
            }

            var prefix = module.Code + ".";
            errors.AddRange(CheckCodes(module, "权限项", module.Permissions.Select(permission => permission.Code), prefix));
            errors.AddRange(CheckCodes(module, "菜单", module.Menus.Select(menu => menu.Code), prefix));
            errors.AddRange(CheckCodes(module, "业务对象", module.BusinessObjects.Select(businessObject => businessObject.Code), prefix));
            errors.AddRange(module.BusinessObjects.SelectMany(businessObject => CheckBusinessObject(module, businessObject)));

            var permissionCodes = module.Permissions.Select(permission => permission.Code).ToHashSet(StringComparer.Ordinal);
            var menuCodes = module.Menus.Select(menu => menu.Code).ToHashSet(StringComparer.Ordinal);
            foreach (var menu in module.Menus)
            {
                if (menu.ParentCode is not null && !menuCodes.Contains(menu.ParentCode))
                {
                    errors.Add($"模块 '{module.Code}' 的菜单 '{menu.Code}' 的上级 '{menu.ParentCode}' 不存在。");
                }

                if (menu.PermissionCode is not null && !permissionCodes.Contains(menu.PermissionCode))
                {
                    errors.Add($"模块 '{module.Code}' 的菜单 '{menu.Code}' 引用了未声明的权限项 '{menu.PermissionCode}'。");
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException("业务模块声明有误：" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }
    }

    private static IEnumerable<string> CheckCodes(IAppModule module, string kind, IEnumerable<string> codes, string prefix)
    {
        var list = codes.ToList();

        foreach (var code in list.Where(code => !code.StartsWith(prefix, StringComparison.Ordinal) || !DeclarationCodePattern().IsMatch(code)))
        {
            yield return $"模块 '{module.Code}' 的{kind} '{code}' 不合法：必须以 '{prefix}' 开头，由小写字母、数字、下划线与点组成。";
        }

        foreach (var duplicate in list.GroupBy(code => code, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            yield return $"模块 '{module.Code}' 的{kind} '{duplicate.Key}' 重复声明。";
        }
    }

    /// <summary>业务对象声明：表在本模块 schema 下；预置字段键合法、不重复，类型配置齐全（ADR 0009）。</summary>
    private static IEnumerable<string> CheckBusinessObject(IAppModule module, BusinessObjectDefinition businessObject)
    {
        var name = $"模块 '{module.Code}' 的业务对象 '{businessObject.Code}'";

        if (businessObject.TableName is null
            || !businessObject.TableName.StartsWith(module.Code + ".", StringComparison.Ordinal)
            || !TableNamePattern().IsMatch(businessObject.TableName))
        {
            yield return $"{name} 的表名 '{businessObject.TableName}' 不合法：必须是 '{module.Code}.<小写蛇形表名>'。";
        }

        var fields = businessObject.SystemFields ?? [];
        foreach (var duplicate in fields.GroupBy(field => field.Key, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            yield return $"{name} 的预置字段 '{duplicate.Key}' 重复声明。";
        }

        foreach (var field in fields)
        {
            if (field.Key is null || !SystemFieldKeyPattern().IsMatch(field.Key) || field.Key == "ext" || field.Key == "id")
            {
                yield return $"{name} 的预置字段键 '{field.Key}' 不合法：必须是 camelCase，且不能是保留的 'id' / 'ext'。";
            }

            if (field.Type is Schemas.FieldType.Attachment or Schemas.FieldType.Formula)
            {
                yield return $"{name} 的预置字段 '{field.Key}' 的类型 {field.Type} 暂不支持（BE-110）。";
            }

            if (field.Type == Schemas.FieldType.Reference && field.Reference is null)
            {
                yield return $"{name} 的预置字段 '{field.Key}' 是引用类型，必须声明引用配置（被引用对象与候选项接口）。";
            }

            if (field.Type != Schemas.FieldType.Reference && field.Reference is not null)
            {
                yield return $"{name} 的预置字段 '{field.Key}' 不是引用类型，不能声明引用配置。";
            }

            var isOptionType = field.Type is Schemas.FieldType.Select or Schemas.FieldType.MultiSelect;
            if (isOptionType && (field.Options is null || field.Options.Count == 0))
            {
                yield return $"{name} 的预置字段 '{field.Key}' 是选择类型，必须声明选项。";
            }

            if (!isOptionType && field.Options is not null)
            {
                yield return $"{name} 的预置字段 '{field.Key}' 不是选择类型，不能声明选项。";
            }

            if (field.Scale is not null && (field.Type != Schemas.FieldType.Decimal || field.Scale is < 0 or > 6))
            {
                yield return $"{name} 的预置字段 '{field.Key}' 的小数位数只适用于 decimal，取值 0–6。";
            }
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9]*$")]
    private static partial Regex ModuleCodePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9]*\.[a-z][a-z0-9_]*$")]
    private static partial Regex TableNamePattern();

    [GeneratedRegex("^[a-z][a-zA-Z0-9]*$")]
    private static partial Regex SystemFieldKeyPattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$")]
    private static partial Regex DeclarationCodePattern();
}
