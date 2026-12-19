using System.Text.Json;
using BaseData.Api.Boms;
using BaseData.Api.DefectItems;
using BaseData.Api.Departments;
using BaseData.Api.Equipments;
using BaseData.Api.EquipmentTypes;
using BaseData.Api.MaterialCategories;
using BaseData.Api.Materials;
using BaseData.Api.Printing;
using BaseData.Api.Processes;
using BaseData.Api.Routings;
using BaseData.Api.Units;
using BaseData.Api.Users;
using BaseData.Application.Boms;
using BaseData.Application.DefectItems;
using BaseData.Application.Departments;
using BaseData.Application.Equipments;
using BaseData.Application.EquipmentTypes;
using BaseData.Application.Import;
using BaseData.Application.MaterialCategories;
using BaseData.Application.Materials;
using BaseData.Application.Processes;
using BaseData.Application.Routings;
using BaseData.Application.Units;
using BaseData.Application.Users;
using BaseData.Contracts.Boms;
using BaseData.Contracts.DefectItems;
using BaseData.Contracts.Departments;
using BaseData.Contracts.Equipments;
using BaseData.Contracts.EquipmentTypes;
using BaseData.Contracts.MaterialCategories;
using BaseData.Contracts.Materials;
using BaseData.Contracts.Processes;
using BaseData.Contracts.Routings;
using BaseData.Contracts.Units;
using BaseData.Contracts.Users;
using BaseData.Domain.Boms;
using BaseData.Domain.DefectItems;
using BaseData.Domain.Departments;
using BaseData.Domain.Users;
using BaseData.Domain.Equipments;
using BaseData.Domain.EquipmentTypes;
using BaseData.Domain.MaterialCategories;
using BaseData.Domain.Units;
using BaseData.Domain.Materials;
using BaseData.Domain.Processes;
using BaseData.Domain.Routings;
using BaseData.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Approval;
using Platform.Kernel.Attachments;
using Platform.Kernel.Importing;
using Platform.Kernel.Lists;
using Platform.Kernel.Modularity;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Printing;
using Platform.Kernel.Schemas;
using Platform.Kernel.Workflow;

namespace BaseData.Api;

/// <summary>基础资料模块（Phase 1）：部门、用户、计量单位、物料分类、物料、不良品项（BE-208）、工序（BE-209）、工艺路线、BOM、设备。</summary>
public sealed class BaseDataModule : IAppModule
{
    public string Code => "basedata";

    public IEnumerable<PermissionDefinition> Permissions => BaseDataPermissions.All;

    /// <summary>菜单（FE-101 起按路由装配页面）：路由 <c>/basedata/department</c> 对应前端页面 key <c>basedata.department.list</c>。</summary>
    public IEnumerable<MenuDefinition> Menus =>
    [
        new("basedata.root", null, null, null, 10),
        new("basedata.department", "basedata.root", "/basedata/department", BaseDataPermissions.DepartmentView, 10),
        new("basedata.user", "basedata.root", "/basedata/user", BaseDataPermissions.UserView, 20),
        new("basedata.unit", "basedata.root", "/basedata/unit", BaseDataPermissions.UnitView, 30),
        new("basedata.material_category", "basedata.root", "/basedata/material-category", BaseDataPermissions.MaterialCategoryView, 40),
        new("basedata.material", "basedata.root", "/basedata/material", BaseDataPermissions.MaterialView, 50),
        new("basedata.bom", "basedata.root", "/basedata/bom", BaseDataPermissions.BomView, 60),
        new("basedata.defect_item", "basedata.root", "/basedata/defect-item", BaseDataPermissions.DefectItemView, 70),
        new("basedata.process", "basedata.root", "/basedata/process", BaseDataPermissions.ProcessView, 80),
        new("basedata.routing", "basedata.root", "/basedata/routing", BaseDataPermissions.RoutingView, 90),
        new("basedata.equipment_type", "basedata.root", "/basedata/equipment-type", BaseDataPermissions.EquipmentTypeView, 100),
        new("basedata.equipment", "basedata.root", "/basedata/equipment", BaseDataPermissions.EquipmentView, 110),
    ];

    /// <summary>部门、用户按数据范围过滤（F-K07）；物料没有部门归属，不做数据范围。</summary>
    public IEnumerable<string> DataScopeObjects => [BaseData.Application.BaseDataDataScopes.User, BaseData.Application.BaseDataDataScopes.Department];

    /// <summary>物料编码可配置规则（BE-107）：默认手工输入；分类段取物料分类编码（BE-114 接入）。</summary>
    public IEnumerable<ReferenceTargetDefinition> ReferenceTargets =>
    [
        new(DepartmentObject.Code, "/api/basedata/departments/lookup"),
        new(MaterialCategoryObject.Code, "/api/basedata/material-categories/lookup"),
        new(UnitObject.Code, "/api/basedata/units/lookup"),
        new(MaterialObject.Code, "/api/basedata/materials/lookup"),
        new(RoutingObject.Code, "/api/basedata/routings/lookup"),
        new(DefectItemObject.Code, "/api/basedata/defect-items/lookup"),
        new(EquipmentTypeObject.Code, "/api/basedata/equipment-types/lookup"),
        new(ProcessObject.Code, "/api/basedata/processes/lookup"),
        new(UserObject.Code, "/api/basedata/processes/report-user-lookup"),
    ];

    public IEnumerable<NumberingObjectDefinition> NumberingObjects =>
    [
        new(MaterialObject.Code) { CategoryKeys = ["category"] },
        new(DepartmentObject.Code),
        new(UserObject.Code),
        new(MaterialCategoryObject.Code),
        new(UnitObject.Code),
        new(BomObject.Code),
        new(DefectItemObject.Code),
        new(EquipmentTypeObject.Code),
        new(EquipmentObject.Code),
        new(ProcessObject.Code),
        new(RoutingObject.Code),
    ];

    /// <summary>
    /// BOM 状态机（F-K05，ADR 0059）：草稿 → 审核中 → 已生效 → 已失效。提交 / 生效 / 失效各有功能权限；驳回、撤回由审批回调以系统身份触发
    /// （审批人不一定持有 BOM 的动作权限），回到草稿。
    /// </summary>
    public IEnumerable<StateMachineDefinition> StateMachines =>
    [
        // 物料状态机（ADR 0092）：草稿 → 启用 ↔ 停用；启用 / 停用沿用物料修改权限。停用后不能被新的 BOM / 工艺路线选用，已有引用不受影响。
        new(
            MaterialObject.Code,
            MaterialStatuses.Draft,
            MaterialStatuses.All,
            [
                new TransitionDefinition(MaterialActions.Enable, [MaterialStatuses.Draft, MaterialStatuses.Disabled], MaterialStatuses.Active, BaseDataPermissions.MaterialUpdate),
                new TransitionDefinition(MaterialActions.Disable, [MaterialStatuses.Active], MaterialStatuses.Disabled, BaseDataPermissions.MaterialUpdate),
            ]),

        new(
            BomObject.Code,
            BomStatuses.Draft,
            BomStatuses.All,
            [
                new TransitionDefinition(BomActions.Submit, [BomStatuses.Draft], BomStatuses.InReview, BaseDataPermissions.BomSubmit),
                new TransitionDefinition(BomActions.Approve, [BomStatuses.InReview], BomStatuses.Active, BaseDataPermissions.BomSubmit),
                new TransitionDefinition(BomActions.Reject, [BomStatuses.InReview], BomStatuses.Draft, BaseDataPermissions.BomSubmit),
                new TransitionDefinition(BomActions.Withdraw, [BomStatuses.InReview], BomStatuses.Draft, BaseDataPermissions.BomSubmit),
                new TransitionDefinition(BomActions.Deactivate, [BomStatuses.Active], BomStatuses.Inactive, BaseDataPermissions.BomDeactivate),
            ]),

        // 工艺路线状态机（BE-210，ADR 0063）：与 BOM 同一套流转
        new(
            RoutingObject.Code,
            RoutingStatuses.Draft,
            RoutingStatuses.All,
            [
                new TransitionDefinition(RoutingActions.Submit, [RoutingStatuses.Draft], RoutingStatuses.InReview, BaseDataPermissions.RoutingSubmit),
                new TransitionDefinition(RoutingActions.Approve, [RoutingStatuses.InReview], RoutingStatuses.Active, BaseDataPermissions.RoutingSubmit),
                new TransitionDefinition(RoutingActions.Reject, [RoutingStatuses.InReview], RoutingStatuses.Draft, BaseDataPermissions.RoutingSubmit),
                new TransitionDefinition(RoutingActions.Withdraw, [RoutingStatuses.InReview], RoutingStatuses.Draft, BaseDataPermissions.RoutingSubmit),
                new TransitionDefinition(RoutingActions.Deactivate, [RoutingStatuses.Active], RoutingStatuses.Inactive, BaseDataPermissions.RoutingDeactivate),
            ]),
    ];

    /// <summary>BOM 生效可走审批流（F-K13，按租户开关）；审批结果经 <see cref="BomApprovalCallback"/> 驱动状态。</summary>
    public IEnumerable<ApprovalObjectDefinition> ApprovalObjects => [new ApprovalObjectDefinition(BomObject.Code), new ApprovalObjectDefinition(RoutingObject.Code)];

    /// <summary>物料可挂附件（图纸、说明书，F-K11）：默认 20MB / 个；查看随物料查看权限，上传 / 删除随物料修改权限。</summary>
    public IEnumerable<AttachmentObjectDefinition> AttachmentObjects =>
    [
        new(MaterialObject.Code, BaseDataPermissions.MaterialView, BaseDataPermissions.MaterialUpdate),
        new(DefectItemObject.Code, BaseDataPermissions.DefectItemView, BaseDataPermissions.DefectItemUpdate),
        new(UnitObject.Code, BaseDataPermissions.UnitView, BaseDataPermissions.UnitUpdate),
        new(MaterialCategoryObject.Code, BaseDataPermissions.MaterialCategoryView, BaseDataPermissions.MaterialCategoryUpdate),
        new(DepartmentObject.Code, BaseDataPermissions.DepartmentView, BaseDataPermissions.DepartmentUpdate),
        new(UserObject.Code, BaseDataPermissions.UserView, BaseDataPermissions.UserUpdate),
        new(EquipmentTypeObject.Code, BaseDataPermissions.EquipmentTypeView, BaseDataPermissions.EquipmentTypeUpdate),

        // 设备档案的附件：说明书、照片（F-B08）
        new(EquipmentObject.Code, BaseDataPermissions.EquipmentView, BaseDataPermissions.EquipmentUpdate),

        // 工序及其子表（报工人员、不良品项）的附件字段随工序的查看 / 修改权限
        new(ProcessObject.Code, BaseDataPermissions.ProcessView, BaseDataPermissions.ProcessUpdate),
        new(ProcessReportUserObject.Code, BaseDataPermissions.ProcessView, BaseDataPermissions.ProcessUpdate),
        new(ProcessDefectItemObject.Code, BaseDataPermissions.ProcessView, BaseDataPermissions.ProcessUpdate),
    ];

    /// <summary>可导入的对象（BE-304）：物料；BOM 表头 + 明细（用 BOM 编码关联，明细行靠它找到所属表头）。</summary>
    public IEnumerable<ImportObjectDefinition> ImportObjects =>
    [
        // 物料状态只经状态机流转（ADR 0092），不开放导入：导入的物料一律为草稿
        new(MaterialObject.Code) { ImportPermission = BaseDataPermissions.MaterialCreate, ExcludedFields = [MaterialFields.Status] },
        new(BomObject.Code) { ImportPermission = BaseDataPermissions.BomCreate, KeyField = BomFields.Code },
        new(UserObject.Code) { ImportPermission = BaseDataPermissions.UserCreate },
    ];

    /// <summary>可打印的对象（FE-306）：物料（二维码标签）与工艺路线（路线卡，明细表为工序行）；打印随各自的查看权限。</summary>
    public IEnumerable<PrintObjectDefinition> PrintObjects =>
    [
        new(MaterialObject.Code) { PrintPermission = BaseDataPermissions.MaterialView },
        new(RoutingObject.Code)
        {
            PrintPermission = BaseDataPermissions.RoutingView,
            Details = [new PrintDetailDefinition(RoutingFields.Steps, RoutingStepObject.Code)],
        },
    ];

    public IEnumerable<BusinessObjectDefinition> BusinessObjects =>
    [
        // 物料（F-B03，BE-012 / BE-115）：预置字段的规则与领域对象 Material 一致
        new BusinessObjectDefinition(MaterialObject.Code, MaterialObject.TableName)
        {
            SystemFields =
            [
                // 编码是否必填取决于编码规则（手工输入时必填，自动生成时忽略提交的值），由 MaterialService 判定，Schema 里不标必填
                new SystemFieldDefinition(MaterialFields.Code, FieldType.Text)
                {
                    Immutable = true, // 编码创建后不可修改（ADR 0013 #6）
                    NeverEmpty = true, // 领域层不允许空编码；默认按编码排序由 (tenant_id, code) 索引提供顺序（ADR 0093）
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Material.CodeMaxLength },
                },
                new SystemFieldDefinition(MaterialFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Material.NameMaxLength },
                },
                new SystemFieldDefinition(MaterialFields.Spec, FieldType.Text)
                {
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Material.SpecMaxLength },
                },
                new SystemFieldDefinition(MaterialFields.CategoryId, FieldType.Reference)
                {
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = MaterialCategoryObject.Code, LookupUrl = "/api/basedata/material-categories/lookup" },
                },
                new SystemFieldDefinition(MaterialFields.MaterialType, FieldType.Select)
                {
                    Required = true,
                    Filterable = true,
                    Options = [.. MaterialTypes.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.material_type.{value}" })],
                },
                new SystemFieldDefinition(MaterialFields.UomId, FieldType.Reference)
                {
                    Required = true,
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = UnitObject.Code, LookupUrl = "/api/basedata/units/lookup" },
                },
                new SystemFieldDefinition(MaterialFields.DefaultRoutingId, FieldType.Reference)
                {
                    // 仅自制件可设；候选项只含已生效的路线（F-B03）
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = RoutingObject.Code, LookupUrl = "/api/basedata/routings/lookup" },
                },
                new SystemFieldDefinition(MaterialFields.Status, FieldType.Select)
                {
                    ReadOnly = true, // 状态只经状态机动作（启用 / 停用）变更
                    DefaultValue = JsonSerializer.SerializeToElement(MaterialStatuses.Draft),
                    Filterable = true,
                    Options = [.. MaterialStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.material_status.{value}" })],
                },
            ],
        },

        // 不良品项（F-B11，BE-208）：编码规则默认手工输入；状态只有启用 / 停用，缺省启用
        new BusinessObjectDefinition(DefectItemObject.Code, DefectItemObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(DefectItemFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = DefectItem.CodeMaxLength },
                },
                new SystemFieldDefinition(DefectItemFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = DefectItem.NameMaxLength },
                },
                new SystemFieldDefinition(DefectItemFields.Status, FieldType.Select)
                {
                    DefaultValue = JsonSerializer.SerializeToElement(DefectItemStatuses.Active),
                    Filterable = true,
                    Options = [.. DefectItemStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.defect_item_status.{value}" })],
                },
            ],
        },

        // 计量单位（F-B01）：精度位数 0–6 为整数，取舍规则三选一，状态启用 / 停用（表里存布尔列）
        new BusinessObjectDefinition(UnitObject.Code, UnitObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(UnitFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Unit.CodeMaxLength },
                },
                new SystemFieldDefinition(UnitFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Unit.NameMaxLength },
                },
                new SystemFieldDefinition(UnitFields.Scale, FieldType.Integer)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { Min = "0", Max = "6" },
                },
                new SystemFieldDefinition(UnitFields.Rounding, FieldType.Select)
                {
                    Required = true,
                    Filterable = true,
                    Options = [.. UnitRoundings.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.unit_rounding.{value}" })],
                },
                new SystemFieldDefinition(UnitFields.Status, FieldType.Select)
                {
                    DefaultValue = JsonSerializer.SerializeToElement(UnitStatuses.Active),
                    Filterable = true,
                    Options = [.. UnitStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.unit_status.{value}" })],
                },
            ],
        },

        // 部门（F-B07）：树形，上级为同对象的引用字段，负责人引用用户；数据范围由 DepartmentRowScope 限定
        new BusinessObjectDefinition(DepartmentObject.Code, DepartmentObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(DepartmentFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Department.CodeMaxLength },
                },
                new SystemFieldDefinition(DepartmentFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Department.NameMaxLength },
                },
                new SystemFieldDefinition(DepartmentFields.ParentId, FieldType.Reference)
                {
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = DepartmentObject.Code, LookupUrl = "/api/basedata/departments/lookup" },
                },
                new SystemFieldDefinition(DepartmentFields.LeaderUserId, FieldType.Reference)
                {
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = UserObject.Code, LookupUrl = "/api/basedata/users/lookup" },
                },
                new SystemFieldDefinition(DepartmentFields.Status, FieldType.Select)
                {
                    DefaultValue = JsonSerializer.SerializeToElement(DepartmentStatuses.Active),
                    Filterable = true,
                    Options = [.. DepartmentStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.department_status.{value}" })],
                },
            ],
        },

        // 用户（F-B09）：账号即编码；所属部门是多值引用（契约 1.3，库中 uuid[] 列）；手机号创建后只能经换绑改；数据范围由 UserRowScope 限定
        new BusinessObjectDefinition(UserObject.Code, UserObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(UserFields.Account, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = AppUser.AccountMaxLength },
                },
                new SystemFieldDefinition(UserFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = AppUser.NameMaxLength },
                },
                new SystemFieldDefinition(UserFields.Phone, FieldType.Text)
                {
                    Required = true,
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { Pattern = "^1[0-9]{10}$" },
                },
                new SystemFieldDefinition(UserFields.DepartmentIds, FieldType.MultiReference)
                {
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = DepartmentObject.Code, LookupUrl = "/api/basedata/departments/lookup" },
                },
                new SystemFieldDefinition(UserFields.Status, FieldType.Select)
                {
                    DefaultValue = JsonSerializer.SerializeToElement(UserStatuses.Active),
                    Filterable = true,
                    Options = [.. UserStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.user_status.{value}" })],
                },
                new SystemFieldDefinition(UserFields.IsTenantAdmin, FieldType.Switch)
                {
                    ReadOnly = true,
                    Filterable = true,
                },
            ],
        },

        // 物料分类（F-B02）：树形，上级为同对象的引用字段；列表是全部分类的平铺结果，前端按 parentId 组树
        new BusinessObjectDefinition(MaterialCategoryObject.Code, MaterialCategoryObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(MaterialCategoryFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = MaterialCategory.CodeMaxLength },
                },
                new SystemFieldDefinition(MaterialCategoryFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = MaterialCategory.NameMaxLength },
                },
                new SystemFieldDefinition(MaterialCategoryFields.ParentId, FieldType.Reference)
                {
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = MaterialCategoryObject.Code, LookupUrl = "/api/basedata/material-categories/lookup" },
                },
                new SystemFieldDefinition(MaterialCategoryFields.CodeSegment, FieldType.Text)
                {
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = MaterialCategory.CodeSegmentMaxLength, Pattern = "^[A-Za-z0-9_\\-./]+$" },
                },
            ],
        },

        // 设备类型（F-B08，BE-305）：租户可维护的设备分类选项，结构同不良品项
        new BusinessObjectDefinition(EquipmentTypeObject.Code, EquipmentTypeObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(EquipmentTypeFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = EquipmentType.CodeMaxLength },
                },
                new SystemFieldDefinition(EquipmentTypeFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = EquipmentType.NameMaxLength },
                },
                new SystemFieldDefinition(EquipmentTypeFields.Status, FieldType.Select)
                {
                    DefaultValue = JsonSerializer.SerializeToElement(EquipmentTypeStatuses.Active),
                    Filterable = true,
                    Options = [.. EquipmentTypeStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.equipment_type_status.{value}" })],
                },
            ],
        },

        // 设备（F-B08，BE-305）：本期只做档案；类型引用设备类型，供应商为文本，状态为在用 / 维修 / 停用 / 报废
        new BusinessObjectDefinition(EquipmentObject.Code, EquipmentObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(EquipmentFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Equipment.CodeMaxLength },
                },
                new SystemFieldDefinition(EquipmentFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Equipment.NameMaxLength },
                },
                new SystemFieldDefinition(EquipmentFields.Model, FieldType.Text)
                {
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Equipment.ModelMaxLength },
                },
                new SystemFieldDefinition(EquipmentFields.TypeId, FieldType.Reference)
                {
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = EquipmentTypeObject.Code, LookupUrl = "/api/basedata/equipment-types/lookup" },
                },
                new SystemFieldDefinition(EquipmentFields.PurchaseDate, FieldType.Date)
                {
                    Filterable = true,
                },
                new SystemFieldDefinition(EquipmentFields.Supplier, FieldType.Text)
                {
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Equipment.SupplierMaxLength },
                },
                new SystemFieldDefinition(EquipmentFields.Status, FieldType.Select)
                {
                    DefaultValue = JsonSerializer.SerializeToElement(EquipmentStatuses.InUse),
                    Filterable = true,
                    Options = [.. EquipmentStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.equipment_status.{value}" })],
                },
            ],
        },

        // 工序（F-B04，BE-209）：报工权限（用户）与不良品项是两个单列子表，没有报工权限行即「所有」用户可报工
        new BusinessObjectDefinition(ProcessObject.Code, ProcessObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(ProcessFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Process.CodeMaxLength },
                },
                new SystemFieldDefinition(ProcessFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Process.NameMaxLength },
                },
                new SystemFieldDefinition(ProcessFields.ProcessingType, FieldType.Select)
                {
                    Required = true,
                    Filterable = true,
                    Options = [.. ProcessingTypes.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.processing_type.{value}" })],
                },
                new SystemFieldDefinition(ProcessFields.Status, FieldType.Select)
                {
                    DefaultValue = JsonSerializer.SerializeToElement(ProcessStatuses.Active),
                    Filterable = true,
                    Options = [.. ProcessStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.process_status.{value}" })],
                },
            ],
            Details =
            [
                new DetailDefinition(ProcessFields.ReportUsers, ProcessReportUserObject.Code, "ui.basedata.process.tab.report_users") { PickerColumn = ProcessRowFields.UserId },
                new DetailDefinition(ProcessFields.DefectItems, ProcessDefectItemObject.Code, "ui.basedata.process.tab.defect_items") { PickerColumn = ProcessRowFields.DefectItemId },
            ],
        },

        // 报工用户 / 不良品项是选择器子表（契约 §4.4，ADR 0064）：行对象只有选择列，不开放自定义字段
        new BusinessObjectDefinition(ProcessReportUserObject.Code, ProcessReportUserObject.TableName)
        {
            CustomFieldsEnabled = false,
            SystemFields =
            [
                new SystemFieldDefinition(ProcessRowFields.UserId, FieldType.Reference)
                {
                    Required = true,
                    Reference = new ReferenceOptions { ObjectCode = UserObject.Code, LookupUrl = "/api/basedata/processes/report-user-lookup" },
                },
            ],
        },

        new BusinessObjectDefinition(ProcessDefectItemObject.Code, ProcessDefectItemObject.TableName)
        {
            CustomFieldsEnabled = false,
            SystemFields =
            [
                new SystemFieldDefinition(ProcessRowFields.DefectItemId, FieldType.Reference)
                {
                    Required = true,
                    Reference = new ReferenceOptions { ObjectCode = DefectItemObject.Code, LookupUrl = "/api/basedata/defect-items/lookup" },
                },
            ],
        },

        // 工艺路线表头（F-B05，BE-210）：状态只经状态机流转（只读）；版本号缺省由服务端取 V1 / 下一个空闲版本，所以不标必填；
        // 适用物料（没有行即通用路线）与工序行是两张子表
        new BusinessObjectDefinition(RoutingObject.Code, RoutingObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(RoutingFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Routing.CodeMaxLength },
                },
                new SystemFieldDefinition(RoutingFields.Name, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Routing.NameMaxLength },
                },
                new SystemFieldDefinition(RoutingFields.VersionNo, FieldType.Text)
                {
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Routing.VersionNoMaxLength },
                },
                new SystemFieldDefinition(RoutingFields.EffectiveDate, FieldType.Date) { Filterable = true },
                new SystemFieldDefinition(RoutingFields.Status, FieldType.Select)
                {
                    ReadOnly = true,
                    DefaultValue = JsonSerializer.SerializeToElement(RoutingStatuses.Draft),
                    Filterable = true,
                    Options = [.. RoutingStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.routing_status.{value}" })],
                },
                new SystemFieldDefinition(RoutingFields.Remark, FieldType.Textarea)
                {
                    Rules = new FieldRules { MaxLength = Routing.RemarkMaxLength },
                },
            ],
            Details =
            [
                new DetailDefinition(RoutingFields.Materials, RoutingMaterialObject.Code, "ui.basedata.routing.tab.materials"),
                new DetailDefinition(RoutingFields.Steps, RoutingStepObject.Code, "ui.basedata.routing.tab.steps") { MinRows = 1, MaxRows = 200 },
            ],
        },

        new BusinessObjectDefinition(RoutingMaterialObject.Code, RoutingMaterialObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(RoutingMaterialFields.MaterialId, FieldType.Reference)
                {
                    Required = true,
                    Reference = new ReferenceOptions { ObjectCode = MaterialObject.Code, LookupUrl = "/api/basedata/materials/lookup" },
                },
            ],
        },

        // 工序行（与契约样例 routing.form.json 对齐）：顺序号与标准工时由服务端维护（只读；标准工时由内核公式引擎求值）；
        // 选定工序后前端带出其加工类型（reference.fill），未提交时服务端同样取工序的缺省；时间单位为小时；标准批量取整为整数（向上）
        new BusinessObjectDefinition(RoutingStepObject.Code, RoutingStepObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(RoutingStepFields.SeqNo, FieldType.Integer) { ReadOnly = true },
                new SystemFieldDefinition(RoutingStepFields.ProcessId, FieldType.Reference)
                {
                    Required = true,
                    Reference = new ReferenceOptions
                    {
                        ObjectCode = ProcessObject.Code,
                        LookupUrl = "/api/basedata/processes/lookup",
                        Fill = new Dictionary<string, string>(StringComparer.Ordinal) { [$"row.{RoutingStepFields.ProcessingType}"] = "processingType" },
                    },
                },
                new SystemFieldDefinition(RoutingStepFields.SetupHours, FieldType.Decimal)
                {
                    Scale = 2,
                    Rules = new FieldRules { Min = "0", Max = "999999999999" },
                },
                new SystemFieldDefinition(RoutingStepFields.UnitHours, FieldType.Decimal)
                {
                    Required = true,
                    Scale = 4,
                    Rules = new FieldRules { Min = "0", Max = "999999999999" },
                },
                new SystemFieldDefinition(RoutingStepFields.StandardBatch, FieldType.Decimal)
                {
                    Scale = 6,
                    Quantity = new QuantityOptions { Scale = 0, RoundingRule = "up" },
                    Rules = new FieldRules { Min = "1", Max = "999999999999" },
                },
                new SystemFieldDefinition(RoutingStepFields.StandardHours, FieldType.Decimal)
                {
                    ReadOnly = true,
                    Scale = RoutingStep.HoursScale,
                },
                new SystemFieldDefinition(RoutingStepFields.ProcessingType, FieldType.Select)
                {
                    Options = [.. ProcessingTypes.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.processing_type.{value}" })],
                },
                new SystemFieldDefinition(RoutingStepFields.Remark, FieldType.Text)
                {
                    Rules = new FieldRules { MaxLength = RoutingStep.RemarkMaxLength },
                },
            ],
        },

        // BOM 表头（F-B06，BE-211）：状态只经状态机流转（只读）；版本号缺省由服务端取下一个空闲版本，所以不标必填；明细见 basedata.bom_line
        new BusinessObjectDefinition(BomObject.Code, BomObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(BomFields.Code, FieldType.Text)
                {
                    Immutable = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Bom.CodeMaxLength },
                },
                new SystemFieldDefinition(BomFields.ParentMaterialId, FieldType.Reference)
                {
                    Required = true,
                    Filterable = true,
                    Reference = new ReferenceOptions { ObjectCode = MaterialObject.Code, LookupUrl = "/api/basedata/materials/lookup" },
                },
                new SystemFieldDefinition(BomFields.VersionNo, FieldType.Text)
                {
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Bom.VersionNoMaxLength },
                },
                new SystemFieldDefinition(BomFields.EffectiveDate, FieldType.Date) { Filterable = true },
                new SystemFieldDefinition(BomFields.Status, FieldType.Select)
                {
                    ReadOnly = true,
                    DefaultValue = JsonSerializer.SerializeToElement(BomStatuses.Draft),
                    Filterable = true,
                    Options = [.. BomStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.bom_status.{value}" })],
                },
                new SystemFieldDefinition(BomFields.Remark, FieldType.Textarea)
                {
                    Rules = new FieldRules { MaxLength = Bom.RemarkMaxLength },
                },
            ],
            Details = [new DetailDefinition(BomFields.Lines, BomLineObject.Code, "ui.basedata.bom.tab.lines") { MinRows = 1 }],
        },

        // BOM 明细行：行号由服务端按提交顺序重排（只读）；用量随子项物料的计量单位舍入（契约 §3.5）
        new BusinessObjectDefinition(BomLineObject.Code, BomLineObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(BomLineFields.LineNo, FieldType.Integer) { ReadOnly = true },
                new SystemFieldDefinition(BomLineFields.ChildMaterialId, FieldType.Reference)
                {
                    Required = true,
                    Reference = new ReferenceOptions { ObjectCode = MaterialObject.Code, LookupUrl = "/api/basedata/materials/lookup" },
                },
                new SystemFieldDefinition(BomLineFields.Qty, FieldType.Decimal)
                {
                    Required = true,
                    Scale = 6,
                    Quantity = new QuantityOptions { UnitFrom = "row.childMaterialId" },
                    Rules = new FieldRules { Min = "0.000001", Max = "999999999999" },
                },
                new SystemFieldDefinition(BomLineFields.LossRate, FieldType.Decimal)
                {
                    Scale = 2,
                    Rules = new FieldRules { Min = "0", Max = "100" },
                },
                new SystemFieldDefinition(BomLineFields.IsKeyPart, FieldType.Switch),
                new SystemFieldDefinition(BomLineFields.Remark, FieldType.Text)
                {
                    Rules = new FieldRules { MaxLength = BomLine.RemarkMaxLength },
                },
            ],
        },
    ];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddBaseDataInfrastructure();
        services.AddScoped<MaterialService>();
        services.AddScoped<PrintValueFilter>();
        services.AddPrintDataSource<MaterialPrintDataSource>();
        services.AddPrintDataSource<RoutingPrintDataSource>();
        services.AddImportHandler<MaterialImportHandler>();
        services.AddImportHandler<BomImportHandler>();
        services.AddImportHandler<UserImportHandler>();
        services.AddScoped<BomService>();
        services.AddScoped<RoutingService>();
        services.AddScoped<DefectItemService>();
        services.AddScoped<EquipmentTypeService>();
        services.AddScoped<EquipmentService>();
        services.AddScoped<ProcessService>();
        services.AddScoped<IApprovalCallback, BomApprovalCallback>();
        services.AddScoped<IApprovalCallback, RoutingApprovalCallback>();
        services.AddScoped<DepartmentService>();
        services.AddScoped<DepartmentRowScope>();
        services.AddScoped<IListRowScope>(provider => provider.GetRequiredService<DepartmentRowScope>());
        services.AddScoped<UnitService>();
        services.AddScoped<MaterialCategoryService>();
        services.AddScoped<UserService>();
        services.AddScoped<UserRowScope>();
        services.AddScoped<IListRowScope>(provider => provider.GetRequiredService<UserRowScope>());
    }

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMaterials();
        endpoints.MapBoms();
        endpoints.MapRoutings();
        endpoints.MapDefectItems();
        endpoints.MapEquipmentTypes();
        endpoints.MapEquipments();
        endpoints.MapProcesses();
        endpoints.MapDepartments();
        endpoints.MapUnits();
        endpoints.MapMaterialCategories();
        endpoints.MapUsers();
    }

    /// <summary>开通租户：生成唯一的租户管理员用户，预置常用计量单位，建好预置角色并把管理员放进「租户管理员」角色（幂等，失败可重试）。</summary>
    public async Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var admin = await context.Services.GetRequiredService<UserService>().ProvisionTenantAdminAsync(context.AdminPhone, cancellationToken).ConfigureAwait(false);
        if (admin.IsFailure)
        {
            throw new InvalidOperationException($"创建租户管理员失败：{admin.Error.Code.Code}");
        }

        await context.Services.GetRequiredService<UnitService>().EnsureDefaultUnitsAsync(cancellationToken).ConfigureAwait(false);
        await context.Services.GetRequiredService<IPrintTemplateProvisioning>().EnsureAsync(BaseDataPrintLayouts.Presets, admin.Value, cancellationToken).ConfigureAwait(false);

        var roles = context.Services.GetRequiredService<IRoleProvisioning>();
        await roles.EnsurePresetRolesAsync(cancellationToken).ConfigureAwait(false);
        await roles.AddUserToPresetRoleAsync(PresetRoles.Admin, admin.Value, cancellationToken).ConfigureAwait(false);
    }
}
