using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Metadata;

/// <summary>菜单接口（FE-007 外壳布局）：<c>GET /api/kernel/menus</c>。</summary>
internal static class MenuEndpoints
{
    public static void MapMenus(this IEndpointRouteBuilder kernel)
    {
        kernel.MapGet("/menus", async (AppModuleCatalog catalog, IPermissionService permissions, ITenantContext tenant, ITenantModules tenantModules, CancellationToken cancellationToken) =>
            {
                // 未开通的模块整体隐藏（BE-403）；内核菜单不属于任何模块，始终保留
                var enabled = tenant.TenantId is { } tenantId
                    ? await tenantModules.GetEnabledAsync(tenantId, cancellationToken).ConfigureAwait(false)
                    : null;
                var modules = catalog.Modules.Where(module => enabled is null || enabled.Contains(module.Code));

                return Results.Ok(MenuTree.Build(
                    modules.SelectMany(module => module.Menus).Concat(KernelMenus.All),
                    await permissions.GetAsync(cancellationToken).ConfigureAwait(false)));
            })
            .RequireAuthorization()
            .WithName("ListMenus")
            .WithSummary("当前用户可见的菜单树")
            .WithDescription("按当前租户开通的模块（BE-403）与当前用户的功能权限（BE-106，租户管理员可见全部）过滤。")
            .Produces<List<MenuNode>>()
            .ExemptFromTenantIsolation("菜单由各模块在代码中声明，所有租户相同，不访问租户数据");
    }
}
