namespace Platform.Kernel.Modularity;

/// <summary>菜单树节点（<c>GET /api/kernel/menus</c> 的响应）。</summary>
/// <param name="Code">菜单代码，如 <c>basedata.material</c>。</param>
/// <param name="TitleKey">显示名资源键 <c>menu.{Code}</c>。</param>
/// <param name="Route">前端路由；目录节点为 <see langword="null"/>。</param>
/// <param name="Children">下级菜单，按同级排序。</param>
public sealed record MenuNode(string Code, string TitleKey, string? Route, IReadOnlyList<MenuNode> Children);

/// <summary>把各模块声明的扁平菜单组装成树。</summary>
public static class MenuTree
{
    /// <summary>只保留当前用户有权限看到的菜单（<see cref="MenuDefinition.PermissionCode"/> 为空的不限），再组装成树。目录节点下没有可见菜单时一并省略。</summary>
    public static IReadOnlyList<MenuNode> Build(IEnumerable<MenuDefinition> menus, Permissions.EffectivePermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(menus);
        ArgumentNullException.ThrowIfNull(permissions);

        return Build(menus.Where(menu => menu.PermissionCode is null || permissions.Has(menu.PermissionCode)));
    }

    /// <summary>
    /// 按 <see cref="MenuDefinition.ParentCode"/> 组装；同级按 <see cref="MenuDefinition.Order"/>、再按代码排序。
    /// 没有路由也没有下级的目录节点不返回（按权限过滤后目录可能为空）。
    /// </summary>
    public static IReadOnlyList<MenuNode> Build(IEnumerable<MenuDefinition> menus)
    {
        ArgumentNullException.ThrowIfNull(menus);

        var byParent = menus.ToLookup(menu => menu.ParentCode, StringComparer.Ordinal);

        // 上级必须存在由 AppModuleCatalog 校验；成环的节点从根到不了，不会被访问
        List<MenuNode> ChildrenOf(string? parentCode) => byParent[parentCode]
            .OrderBy(menu => menu.Order)
            .ThenBy(menu => menu.Code, StringComparer.Ordinal)
            .Select(menu => new MenuNode(menu.Code, menu.TitleKey, menu.Route, ChildrenOf(menu.Code)))
            .Where(node => node.Route is not null || node.Children.Count > 0)
            .ToList();

        return ChildrenOf(null);
    }
}
