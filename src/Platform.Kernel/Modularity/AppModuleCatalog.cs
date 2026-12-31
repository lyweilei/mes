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
            errors.AddRange(module.BusinessObjects.SelectMany(businessObject => CheckDetails(module, businessObject)));

            var permissionCodes = module.Permissions.Select(permission => permission.Code).ToHashSet(StringComparer.Ordinal);
            errors.AddRange(CheckCodes(module, "通知事件", module.NotificationEvents.Select(item => item.EventCode), prefix));
            errors.AddRange(module.NotificationEvents
                .Where(item => !item.HasOwner && item.DefaultRecipients.Any(recipient => recipient.Kind == Messaging.NotificationRecipientKind.Owner))
                .Select(item => $"模块 '{module.Code}' 的通知事件 '{item.EventCode}' 没有单据负责人，默认接收人不能是「单据负责人」。"));
            errors.AddRange(CheckCodes(module, "审批对象", module.ApprovalObjects.Select(item => item.ObjectCode), prefix));
            errors.AddRange(CheckCodes(module, "打印对象", module.PrintObjects.Select(item => item.ObjectCode), prefix));
            errors.AddRange(module.PrintObjects
                .Where(item => item.PrintPermission is not null && !permissionCodes.Contains(item.PrintPermission))
                .Select(item => $"模块 '{module.Code}' 的打印对象 '{item.ObjectCode}' 使用了未声明的权限项 '{item.PrintPermission}'。"));
            errors.AddRange(module.PrintObjects
                .SelectMany(item => item.Details.GroupBy(detail => detail.Key, StringComparer.Ordinal).Where(group => group.Count() > 1)
                    .Select(group => $"模块 '{module.Code}' 的打印对象 '{item.ObjectCode}' 的明细表 '{group.Key}' 重复声明。")));
            errors.AddRange(CheckCodes(module, "导入对象", module.ImportObjects.Select(item => item.ObjectCode), prefix));
            errors.AddRange(module.ImportObjects.SelectMany(item => CheckImportObject(module, item, permissionCodes)));
            errors.AddRange(CheckCodes(module, "状态机对象", module.StateMachines.Select(machine => machine.ObjectCode), prefix));
            errors.AddRange(module.StateMachines.SelectMany(machine => CheckStateMachine(module, machine, permissionCodes)));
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

            var isReferenceType = field.Type is Schemas.FieldType.Reference or Schemas.FieldType.MultiReference;
            if (isReferenceType && field.Reference is null)
            {
                yield return $"{name} 的预置字段 '{field.Key}' 是引用类型，必须声明引用配置（被引用对象与候选项接口）。";
            }

            if (!isReferenceType && field.Reference is not null)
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

            if (field.Scale is not null && (!Schemas.FieldTypeKinds.IsDecimalKind(field.Type) || field.Scale is < 0 or > 6))
            {
                yield return $"{name} 的预置字段 '{field.Key}' 的小数位数只适用于 decimal / money，取值 0–6。";
            }
        }
    }

    /// <summary>
    /// 选择器子表声明（契约 §4.4，1.2）：行对象只有选择列这一个预置引用列，且不开放自定义字段，
    /// 这样选择器子表不会有「额外列」（ADR 0064 #2）。
    /// </summary>
    private static IEnumerable<string> CheckPicker(IAppModule module, string name, DetailDefinition detail)
    {
        var row = module.BusinessObjects.FirstOrDefault(item => item.Code == detail.ObjectCode);
        if (row is null)
        {
            yield break; // 行对象不存在已由上面的检查报告
        }

        var fields = row.SystemFields ?? [];
        var column = fields.FirstOrDefault(field => field.Key == detail.PickerColumn);
        if (column is null || column.Type != Schemas.FieldType.Reference)
        {
            yield return $"{name} 的选择器子表 '{detail.Key}' 的选择列 '{detail.PickerColumn}' 必须是行对象 '{row.Code}' 的预置引用字段。";
        }

        if (fields.Count != 1)
        {
            yield return $"{name} 的选择器子表 '{detail.Key}' 的行对象 '{row.Code}' 只能有选择列这一个预置字段。";
        }

        if (row.CustomFieldsEnabled)
        {
            yield return $"{name} 的选择器子表 '{detail.Key}' 的行对象 '{row.Code}' 不能开放自定义字段（CustomFieldsEnabled = false）。";
        }
    }

    /// <summary>导入对象声明：须是本模块登记的业务对象，权限项已声明；关联键是预置字段，有明细时必须声明。</summary>
    private static IEnumerable<string> CheckImportObject(IAppModule module, Importing.ImportObjectDefinition item, HashSet<string> permissionCodes)
    {
        var name = $"模块 '{module.Code}' 的导入对象 '{item.ObjectCode}'";
        var businessObject = module.BusinessObjects.FirstOrDefault(candidate => candidate.Code == item.ObjectCode);
        if (businessObject is null)
        {
            yield return $"{name} 必须是本模块登记的业务对象。";
            yield break;
        }

        if (item.ImportPermission is not null && !permissionCodes.Contains(item.ImportPermission))
        {
            yield return $"{name} 使用了未声明的权限项 '{item.ImportPermission}'。";
        }

        if (item.KeyField is null)
        {
            if ((businessObject.Details ?? []).Count > 0)
            {
                yield return $"{name} 有明细子表，必须声明关联键字段（KeyField）。";
            }
        }
        else if (!(businessObject.SystemFields ?? []).Any(field => field.Key == item.KeyField))
        {
            yield return $"{name} 的关联键 '{item.KeyField}' 不是预置字段。";
        }
    }

    /// <summary>明细子表声明：键合法且不与表头字段 / 其他子表重名，行对象是本模块登记的另一个对象，行数限制合理（契约 §4.4）。</summary>
    private static IEnumerable<string> CheckDetails(IAppModule module, BusinessObjectDefinition businessObject)
    {
        var details = businessObject.Details ?? [];
        if (details.Count == 0)
        {
            yield break;
        }

        var name = $"模块 '{module.Code}' 的业务对象 '{businessObject.Code}'";
        var headerKeys = (businessObject.SystemFields ?? []).Select(field => field.Key).ToHashSet(StringComparer.Ordinal);
        var objectCodes = module.BusinessObjects.Select(item => item.Code).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var detail in details)
        {
            if (detail.Key is null || !SystemFieldKeyPattern().IsMatch(detail.Key) || detail.Key is "ext" or "id")
            {
                yield return $"{name} 的明细子表键 '{detail.Key}' 不合法：必须是 camelCase，且不能是保留的 'id' / 'ext'。";
            }
            else if (headerKeys.Contains(detail.Key) || !seen.Add(detail.Key))
            {
                yield return $"{name} 的明细子表键 '{detail.Key}' 与表头字段或其他子表重名。";
            }

            if (detail.ObjectCode is null || detail.ObjectCode == businessObject.Code || !objectCodes.Contains(detail.ObjectCode))
            {
                yield return $"{name} 的明细子表 '{detail.Key}' 的行对象 '{detail.ObjectCode}' 必须是本模块登记的另一个业务对象。";
            }

            if (string.IsNullOrWhiteSpace(detail.TitleKey))
            {
                yield return $"{name} 的明细子表 '{detail.Key}' 必须给出标题资源键。";
            }

            if (detail.PickerColumn is not null)
            {
                foreach (var problem in CheckPicker(module, name, detail))
                {
                    yield return problem;
                }
            }

            if (detail.MinRows is < 0 || detail.MaxRows is < 1 || detail.MinRows is { } min && detail.MaxRows is { } max && min > max)
            {
                yield return $"{name} 的明细子表 '{detail.Key}' 的行数限制不合法。";
            }
        }
    }

    /// <summary>状态机声明：状态与动作命名合法，流转引用的状态存在，同一来源状态下动作唯一，动作权限项已声明（F-K05）。</summary>
    private static IEnumerable<string> CheckStateMachine(IAppModule module, Workflow.StateMachineDefinition machine, HashSet<string> permissionCodes)
    {
        var name = $"模块 '{module.Code}' 的状态机 '{machine.ObjectCode}'";
        var states = (machine.States ?? []).ToList();

        foreach (var state in states.Where(state => !WorkflowNamePattern().IsMatch(state ?? string.Empty)))
        {
            yield return $"{name} 的状态 '{state}' 不合法：必须是小写蛇形。";
        }

        foreach (var duplicate in states.GroupBy(state => state, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            yield return $"{name} 的状态 '{duplicate.Key}' 重复声明。";
        }

        if (!states.Contains(machine.InitialState, StringComparer.Ordinal))
        {
            yield return $"{name} 的初始状态 '{machine.InitialState}' 不在状态列表中。";
        }

        var seen = new HashSet<(string From, string Action)>();
        foreach (var transition in machine.Transitions ?? [])
        {
            if (!WorkflowNamePattern().IsMatch(transition.Action))
            {
                yield return $"{name} 的动作 '{transition.Action}' 不合法：必须是小写蛇形。";
            }

            if (!states.Contains(transition.To, StringComparer.Ordinal))
            {
                yield return $"{name} 的动作 '{transition.Action}' 的目标状态 '{transition.To}' 不存在。";
            }

            if (transition.From is null || transition.From.Count == 0)
            {
                yield return $"{name} 的动作 '{transition.Action}' 没有来源状态。";
            }

            foreach (var from in transition.From ?? [])
            {
                if (!states.Contains(from, StringComparer.Ordinal))
                {
                    yield return $"{name} 的动作 '{transition.Action}' 的来源状态 '{from}' 不存在。";
                }
                else if (!seen.Add((from, transition.Action)))
                {
                    yield return $"{name} 在状态 '{from}' 下动作 '{transition.Action}' 重复声明。";
                }
            }

            if (transition.PermissionCode is null || !permissionCodes.Contains(transition.PermissionCode))
            {
                yield return $"{name} 的动作 '{transition.Action}' 引用了未声明的权限项 '{transition.PermissionCode}'。";
            }
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(_[a-z0-9]+)*$")]
    private static partial Regex WorkflowNamePattern();

    [GeneratedRegex("^[a-z][a-z0-9]*$")]
    private static partial Regex ModuleCodePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9]*\.[a-z][a-z0-9_]*$")]
    private static partial Regex TableNamePattern();

    [GeneratedRegex("^[a-z][a-zA-Z0-9]*$")]
    private static partial Regex SystemFieldKeyPattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$")]
    private static partial Regex DeclarationCodePattern();
}
