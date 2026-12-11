using Platform.Kernel.Modularity;

namespace Platform.Kernel.Permissions;

/// <summary>权限目录：各模块声明的功能权限项 + 内核自带项；预置角色的默认授权也由此产出。</summary>
internal sealed class PermissionCatalog
{
    private readonly Dictionary<string, (PermissionDefinition Definition, string Module)> _items;

    public PermissionCatalog(AppModuleCatalog modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        _items = KernelPermissions.All.Select(item => (Item: item, Module: "kernel"))
            .Concat(modules.Modules.SelectMany(module => module.Permissions.Select(item => (Item: item, Module: module.Code))))
            .ToDictionary(pair => pair.Item.Code, pair => (pair.Item, pair.Module), StringComparer.Ordinal);
        ObjectCodes =
        [
            .. modules.Modules.SelectMany(module => module.BusinessObjects.Select(item => item.Code).Concat(module.DataScopeObjects))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
        ];
    }

    public IReadOnlyList<string> ObjectCodes { get; }

    public IEnumerable<(PermissionDefinition Definition, string Module)> Items => _items.Values;

    public bool Contains(string code) => _items.ContainsKey(code);

    /// <summary>预置角色默认拥有的权限项。管理员预置角色隐含全部，这里也列出全部，复制后即得到完整权限。</summary>
    public IReadOnlyList<string> ForPreset(string presetKey) =>
        [.. _items.Values.Where(item => presetKey == PresetRoles.Admin || item.Definition.PresetRoles.Contains(presetKey, StringComparer.Ordinal)).Select(item => item.Definition.Code).Order(StringComparer.Ordinal)];

    /// <summary>预置角色的默认数据范围（ADR 0028）。</summary>
    public static DataScopeKind DefaultScopeOf(string presetKey) => presetKey switch
    {
        PresetRoles.Admin or PresetRoles.ProcessEngineer => DataScopeKind.All,
        PresetRoles.ShopSupervisor => DataScopeKind.DepartmentAndChildren,
        _ => DataScopeKind.Self,
    };
}
