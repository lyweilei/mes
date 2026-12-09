namespace Platform.Kernel.Modularity;

/// <summary>功能权限项，如 <c>basedata.material.create</c>。显示名资源键为 <c>perm.{Code}</c>（docs/standards/05）。</summary>
public sealed record PermissionDefinition(string Code)
{
    /// <summary>显示名资源键。</summary>
    public string NameKey => $"perm.{Code}";
}

/// <summary>菜单树节点。显示名资源键为 <c>menu.{Code}</c>（docs/standards/05）。</summary>
/// <param name="Code">菜单代码，如 <c>basedata.material</c>。</param>
/// <param name="ParentCode">上级菜单代码；顶级菜单为 <see langword="null"/>。</param>
/// <param name="Route">前端路由；目录节点为 <see langword="null"/>。</param>
/// <param name="PermissionCode">可见所需的权限项；不需要权限时为 <see langword="null"/>。</param>
/// <param name="Order">同级排序，小的在前。</param>
public sealed record MenuDefinition(string Code, string? ParentCode, string? Route, string? PermissionCode, int Order)
{
    /// <summary>显示名资源键。</summary>
    public string TitleKey => $"menu.{Code}";
}

/// <summary>可扩展业务对象（支持自定义字段），由元数据内核登记。</summary>
/// <param name="Code">业务对象代码，如 <c>basedata.material</c>。</param>
/// <param name="TableName">带 schema 的表名，如 <c>basedata.material</c>。</param>
public sealed record BusinessObjectDefinition(string Code, string TableName);

/// <summary>租户开通上下文。</summary>
/// <param name="TenantId">新开通的租户。</param>
/// <param name="Services">本次开通作用域内的服务。</param>
public sealed record TenantProvisionContext(Guid TenantId, IServiceProvider Services);
