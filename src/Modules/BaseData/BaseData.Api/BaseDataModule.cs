using BaseData.Api.Departments;
using BaseData.Api.Materials;
using BaseData.Api.Users;
using BaseData.Application.Departments;
using BaseData.Application.Materials;
using BaseData.Application.Users;
using BaseData.Contracts.Materials;
using BaseData.Domain.Materials;
using BaseData.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Modularity;
using Platform.Kernel.Schemas;

namespace BaseData.Api;

/// <summary>基础资料模块（Phase 1）：部门、用户、计量单位、物料分类、物料、不良品项、工序、工艺路线、BOM、设备。</summary>
public sealed class BaseDataModule : IAppModule
{
    public string Code => "basedata";

    public IEnumerable<PermissionDefinition> Permissions => [];

    public IEnumerable<MenuDefinition> Menus => [];

    public IEnumerable<BusinessObjectDefinition> BusinessObjects =>
    [
        // Phase 0 简化版物料（BE-012）：预置字段的规则与领域对象 Material 一致
        new BusinessObjectDefinition(MaterialObject.Code, MaterialObject.TableName)
        {
            SystemFields =
            [
                new SystemFieldDefinition(MaterialFields.Code, FieldType.Text)
                {
                    Required = true,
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
                new SystemFieldDefinition(MaterialFields.UnitName, FieldType.Text)
                {
                    Required = true,
                    Filterable = true,
                    Rules = new FieldRules { MaxLength = Material.UnitNameMaxLength },
                },
            ],
        },
    ];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddBaseDataInfrastructure();
        services.AddScoped<MaterialService>();
        services.AddScoped<DepartmentService>();
        services.AddScoped<UserService>();
    }

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMaterials();
        endpoints.MapDepartments();
        endpoints.MapUsers();
    }

    /// <summary>开通租户：生成唯一的租户管理员用户（幂等，失败可重试）。</summary>
    public async Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var result = await context.Services.GetRequiredService<UserService>().ProvisionTenantAdminAsync(context.AdminPhone, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"创建租户管理员失败：{result.Error.Code.Code}");
        }
    }
}
