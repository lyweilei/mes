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
        kernel.MapGet("/menus", async (AppModuleCatalog catalog, IPermissionService permissions, CancellationToken cancellationToken) =>
                Results.Ok(MenuTree.Build(
                    catalog.Modules.SelectMany(module => module.Menus).Concat(KernelMenus.All), await permissions.GetAsync(cancellationToken).ConfigureAwait(false))))
            .RequireAuthorization()
            .WithName("ListMenus")
            .WithSummary("当前用户可见的菜单树")
            .WithDescription("按当前用户的功能权限过滤（BE-106，租户管理员可见全部）；按租户开通的模块过滤（BE-403）后续补上。")
            .Produces<List<MenuNode>>()
            .ExemptFromTenantIsolation("菜单由各模块在代码中声明，所有租户相同，不访问租户数据");
    }
}
