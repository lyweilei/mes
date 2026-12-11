using Platform.Kernel.Modularity;

namespace Platform.Kernel.Permissions;

/// <summary>内核自身的功能权限项（角色与权限、字段管理）。与模块声明的权限项一起出现在权限目录里，前缀 <c>kernel.</c>。</summary>
public static class KernelPermissions
{
    public const string RoleView = "kernel.role.view";

    public const string RoleManage = "kernel.role.manage";

    public const string NumberingView = "kernel.numbering.view";

    public const string NumberingManage = "kernel.numbering.manage";

    public const string FieldManage = "kernel.field.manage";

    /// <summary>权限变更即时生效，本项只给租户管理员（预置角色 admin 隐含全部权限）。</summary>
    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(RoleView),
        new(RoleManage),
        new(FieldManage),
        new(NumberingView),
        new(NumberingManage),
    ];
}
