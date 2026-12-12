using BaseData.Api.Departments;
using BaseData.Api.MaterialCategories;
using BaseData.Api.Materials;
using BaseData.Api.Units;
using BaseData.Api.Users;
using BaseData.Application.Departments;
using BaseData.Application.MaterialCategories;
using BaseData.Application.Materials;
using BaseData.Application.Units;
using BaseData.Application.Users;
using BaseData.Contracts.MaterialCategories;
using BaseData.Contracts.Materials;
using BaseData.Contracts.Units;
using BaseData.Domain.Materials;
using BaseData.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Attachments;
using Platform.Kernel.Modularity;
using Platform.Kernel.Numbering;
using Platform.Kernel.Permissions;
using Platform.Kernel.Schemas;

namespace BaseData.Api;

/// <summary>基础资料模块（Phase 1）：部门、用户、计量单位、物料分类、物料、不良品项、工序、工艺路线、BOM、设备。</summary>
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
    ];

    /// <summary>部门、用户按数据范围过滤（F-K07）；物料没有部门归属，不做数据范围。</summary>
    public IEnumerable<string> DataScopeObjects => [BaseData.Application.BaseDataDataScopes.User, BaseData.Application.BaseDataDataScopes.Department];

    /// <summary>物料编码可配置规则（BE-107）：默认手工输入；分类段取物料分类编码（BE-114 接入）。</summary>
    public IEnumerable<ReferenceTargetDefinition> ReferenceTargets =>
    [
        new(MaterialCategoryObject.Code, "/api/basedata/material-categories/lookup"),
        new(UnitObject.Code, "/api/basedata/units/lookup"),
    ];

    public IEnumerable<NumberingObjectDefinition> NumberingObjects =>
    [
        new(MaterialObject.Code) { CategoryKeys = ["category"] },
        new(MaterialCategoryObject.Code),
    ];

    /// <summary>物料可挂附件（图纸、说明书，F-K11）：默认 20MB / 个；查看随物料查看权限，上传 / 删除随物料修改权限。</summary>
    public IEnumerable<AttachmentObjectDefinition> AttachmentObjects =>
    [
        new(MaterialObject.Code, BaseDataPermissions.MaterialView, BaseDataPermissions.MaterialUpdate),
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
                new SystemFieldDefinition(MaterialFields.Status, FieldType.Select)
                {
                    Filterable = true,
                    Options = [.. MaterialStatuses.All.Select(value => new FieldOption { Value = value, LabelKey = $"enum.basedata.material_status.{value}" })],
                },
            ],
        },
    ];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddBaseDataInfrastructure();
        services.AddScoped<MaterialService>();
        services.AddScoped<DepartmentService>();
        services.AddScoped<UnitService>();
        services.AddScoped<MaterialCategoryService>();
        services.AddScoped<UserService>();
    }

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMaterials();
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

        var roles = context.Services.GetRequiredService<IRoleProvisioning>();
        await roles.EnsurePresetRolesAsync(cancellationToken).ConfigureAwait(false);
        await roles.AddUserToPresetRoleAsync(PresetRoles.Admin, admin.Value, cancellationToken).ConfigureAwait(false);
    }
}
