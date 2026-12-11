namespace Platform.Kernel.Permissions;

/// <summary>预置角色（PRD F-K07）。预置角色不可修改、不可删除，租户可复制后修改。显示名资源键为 <c>enum.kernel.preset_role.{键}</c>。</summary>
public static class PresetRoles
{
    /// <summary>租户管理员：拥有全部功能权限、全部数据、所有字段可写；成员只有租户管理员本人（开通租户时加入）。</summary>
    public const string Admin = "admin";

    public const string ProcessEngineer = "process_engineer";

    public const string ShopSupervisor = "shop_supervisor";

    public const string ShopWorker = "shop_worker";

    /// <summary>全部预置角色键，按展示顺序。</summary>
    public static IReadOnlyList<string> All { get; } = [Admin, ProcessEngineer, ShopSupervisor, ShopWorker];

    public static string NameKey(string presetKey) => $"enum.kernel.preset_role.{presetKey}";
}
