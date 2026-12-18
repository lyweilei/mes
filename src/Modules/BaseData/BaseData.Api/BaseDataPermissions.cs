using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions;

namespace BaseData.Api;

/// <summary>基础资料模块的功能权限项（F-K07）：<c>basedata.&lt;对象&gt;.&lt;动作&gt;</c>，显示名资源键 <c>perm.&lt;权限项&gt;</c>。</summary>
internal static class BaseDataPermissions
{
    public const string MaterialView = "basedata.material.view";
    public const string MaterialCreate = "basedata.material.create";
    public const string MaterialUpdate = "basedata.material.update";
    public const string MaterialDelete = "basedata.material.delete";
    public const string MaterialExport = "basedata.material.export";

    public const string DefectItemView = "basedata.defect_item.view";
    public const string DefectItemCreate = "basedata.defect_item.create";
    public const string DefectItemUpdate = "basedata.defect_item.update";
    public const string DefectItemDelete = "basedata.defect_item.delete";
    public const string DefectItemExport = "basedata.defect_item.export";
    public const string EquipmentTypeView = "basedata.equipment_type.view";
    public const string EquipmentTypeCreate = "basedata.equipment_type.create";
    public const string EquipmentTypeUpdate = "basedata.equipment_type.update";
    public const string EquipmentTypeDelete = "basedata.equipment_type.delete";
    public const string EquipmentTypeExport = "basedata.equipment_type.export";
    public const string EquipmentView = "basedata.equipment.view";
    public const string EquipmentCreate = "basedata.equipment.create";
    public const string EquipmentUpdate = "basedata.equipment.update";
    public const string EquipmentDelete = "basedata.equipment.delete";
    public const string EquipmentExport = "basedata.equipment.export";

    public const string ProcessView = "basedata.process.view";
    public const string ProcessCreate = "basedata.process.create";
    public const string ProcessUpdate = "basedata.process.update";
    public const string ProcessDelete = "basedata.process.delete";
    public const string ProcessExport = "basedata.process.export";

    public const string BomView = "basedata.bom.view";
    public const string BomCreate = "basedata.bom.create";
    public const string BomUpdate = "basedata.bom.update";
    public const string BomDelete = "basedata.bom.delete";
    public const string BomSubmit = "basedata.bom.submit";
    public const string BomDeactivate = "basedata.bom.deactivate";

    public const string RoutingView = "basedata.routing.view";
    public const string RoutingCreate = "basedata.routing.create";
    public const string RoutingUpdate = "basedata.routing.update";
    public const string RoutingDelete = "basedata.routing.delete";
    public const string RoutingSubmit = "basedata.routing.submit";
    public const string RoutingDeactivate = "basedata.routing.deactivate";

    public const string DepartmentView = "basedata.department.view";
    public const string DepartmentCreate = "basedata.department.create";
    public const string DepartmentUpdate = "basedata.department.update";
    public const string DepartmentDelete = "basedata.department.delete";
    public const string DepartmentExport = "basedata.department.export";

    public const string UnitView = "basedata.unit.view";
    public const string UnitCreate = "basedata.unit.create";
    public const string UnitUpdate = "basedata.unit.update";
    public const string UnitDelete = "basedata.unit.delete";
    public const string UnitExport = "basedata.unit.export";

    public const string MaterialCategoryView = "basedata.material_category.view";
    public const string MaterialCategoryCreate = "basedata.material_category.create";
    public const string MaterialCategoryUpdate = "basedata.material_category.update";
    public const string MaterialCategoryDelete = "basedata.material_category.delete";
    public const string MaterialCategoryExport = "basedata.material_category.export";

    public const string UserView = "basedata.user.view";
    public const string UserCreate = "basedata.user.create";
    public const string UserUpdate = "basedata.user.update";
    public const string UserExport = "basedata.user.export";

    /// <summary>
    /// 全部权限项及预置角色的默认授权（租户管理员隐含全部）：工艺员维护物料与 BOM（「生效」权限默认不授予任何预置角色：开启审批时由审批人决定，关闭审批时由租户管理员或被授权者生效）；车间主管、车间工人只读物料，主管另可查看部门与用户。
    /// 租户可复制预置角色后调整。
    /// </summary>
    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(MaterialView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(MaterialCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(MaterialUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(MaterialDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(MaterialExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(DefectItemView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(DefectItemCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(DefectItemUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(DefectItemDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(DefectItemExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(EquipmentTypeView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(EquipmentTypeCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(EquipmentTypeUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(EquipmentTypeDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(EquipmentTypeExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(EquipmentView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(EquipmentCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(EquipmentUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(EquipmentDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(EquipmentExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(ProcessView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(ProcessCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(ProcessUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(ProcessDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(ProcessExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(BomView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(BomCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(BomUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(BomDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(BomSubmit) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(BomDeactivate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(RoutingView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(RoutingCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(RoutingUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(RoutingDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(RoutingSubmit) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(RoutingDeactivate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(UnitView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(UnitCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(UnitUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(UnitDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(UnitExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(MaterialCategoryView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor, PresetRoles.ShopWorker] },
        new(MaterialCategoryCreate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(MaterialCategoryUpdate) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(MaterialCategoryDelete) { PresetRoles = [PresetRoles.ProcessEngineer] },
        new(MaterialCategoryExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(DepartmentView) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(DepartmentCreate),
        new(DepartmentUpdate),
        new(DepartmentDelete),
        new(DepartmentExport) { PresetRoles = [PresetRoles.ProcessEngineer, PresetRoles.ShopSupervisor] },
        new(UserView) { PresetRoles = [PresetRoles.ShopSupervisor] },
        new(UserCreate),
        new(UserUpdate),
        new(UserExport) { PresetRoles = [PresetRoles.ShopSupervisor] },
    ];
}
