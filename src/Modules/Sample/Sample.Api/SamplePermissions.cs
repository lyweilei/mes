using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions;

namespace Sample.Api;

/// <summary>样例模块的功能权限项（F-K07）：<c>sample.&lt;对象&gt;.&lt;动作&gt;</c>，显示名资源键 <c>perm.&lt;权限项&gt;</c>。</summary>
internal static class SamplePermissions
{
    public const string VoucherView = "sample.voucher.view";
    public const string VoucherCreate = "sample.voucher.create";
    public const string VoucherUpdate = "sample.voucher.update";
    public const string VoucherDelete = "sample.voucher.delete";
    public const string VoucherExport = "sample.voucher.export";
    public const string VoucherSubmit = "sample.voucher.submit";
    public const string VoucherComplete = "sample.voucher.complete";
    public const string VoucherCancel = "sample.voucher.cancel";

    /// <summary>全部权限项及预置角色的默认授权（租户管理员隐含全部）：工艺员维护与流转，车间主管查看、导出并可完成，车间工人只读。</summary>
    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(VoucherView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(VoucherCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(VoucherUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(VoucherDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(VoucherExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(VoucherSubmit) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(VoucherComplete) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(VoucherCancel) { PresetRoles = [PresetRoles.ProcessEngineer] },
    ];
}
