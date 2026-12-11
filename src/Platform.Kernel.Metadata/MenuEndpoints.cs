using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Modularity;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Metadata;

/// <summary>菜单接口（FE-007 外壳布局）：<c>GET /api/kernel/menus</c>。</summary>
internal static class MenuEndpoints
{
    public static void MapMenus(this IEndpointRouteBuilder kernel)
    {
        kernel.MapGet("/menus", (AppModuleCatalog catalog) =>
                Results.Ok(MenuTree.Build(catalog.Modules.SelectMany(module => module.Menus))))
            .RequireAuthorization()
            .WithName("ListMenus")
            .WithSummary("当前用户可见的菜单树")
            .WithDescription("目前返回各模块声明的全部菜单；按功能权限（BE-106）与租户开通模块（BE-403）过滤后续补上。")
            .Produces<List<MenuNode>>()
            .ExemptFromTenantIsolation("菜单由各模块在代码中声明，所有租户相同，不访问租户数据");
    }
}
