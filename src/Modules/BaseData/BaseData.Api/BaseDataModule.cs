using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Modularity;

namespace BaseData.Api;

/// <summary>基础资料模块（Phase 1）：部门、用户、计量单位、物料分类、物料、不良品项、工序、工艺路线、BOM、设备。</summary>
public sealed class BaseDataModule : IAppModule
{
    public string Code => "basedata";

    public IEnumerable<PermissionDefinition> Permissions => [];

    public IEnumerable<MenuDefinition> Menus => [];

    public IEnumerable<BusinessObjectDefinition> BusinessObjects => [];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
    }

    public void RegisterEndpoints(IEndpointRouteBuilder endpoints)
    {
    }

    public Task OnTenantProvisionedAsync(TenantProvisionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}
