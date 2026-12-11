using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;

namespace Platform.Kernel.Permissions;

/// <summary>
/// 角色与权限接口（F-K07），挂在 <c>/api/kernel</c> 下：权限目录、当前用户的权限、角色管理。
/// 读取需要 <c>kernel.role.view</c>，修改需要 <c>kernel.role.manage</c>。
/// </summary>
internal static class PermissionEndpoints
{
    public static void MapPermissions(this IEndpointRouteBuilder kernel)
    {
        kernel.MapGet("/permissions/me", async (IPermissionService permissions, PermissionCatalog catalog, CancellationToken cancellationToken) =>
            {
                var effective = await permissions.GetAsync(cancellationToken).ConfigureAwait(false);
                return Results.Ok(new MyPermissionsDto
                {
                    IsAdmin = effective.IsAdmin,
                    Codes = [.. (effective.IsAdmin ? catalog.Items.Select(item => item.Definition.Code) : effective.Codes).Order(StringComparer.Ordinal)],
                });
            })
            .RequireAuthorization()
            .WithName("GetMyPermissions")
            .WithSummary("当前用户的功能权限（前端据此显示入口与按钮；后端另行强制校验）")
            .Produces<MyPermissionsDto>()
            .ExemptFromTenantIsolation("只返回当前登录用户自己的权限，不接收任何资源标识");

        kernel.MapGet("/permissions/catalog", (PermissionCatalog catalog) =>
                Results.Ok(new PermissionCatalogDto
                {
                    Items = [.. catalog.Items.OrderBy(item => item.Definition.Code, StringComparer.Ordinal)
                        .Select(item => new PermissionItemDto { Code = item.Definition.Code, NameKey = item.Definition.NameKey, Module = item.Module })],
                    ObjectCodes = catalog.ObjectCodes,
                }))
            .RequireAuthorization()
            .RequirePermission(KernelPermissions.RoleView)
            .WithName("GetPermissionCatalog")
            .WithSummary("权限目录：全部功能权限项与可设数据范围 / 字段权限的业务对象")
            .Produces<PermissionCatalogDto>()
            .ExemptFromTenantIsolation("权限项由各模块在代码中声明，所有租户相同，不访问租户数据");

        var roles = kernel.MapGroup("/roles").RequireAuthorization();

        kernel.MapGet("/roles", async (RoleService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequireAuthorization()
            .RequirePermission(KernelPermissions.RoleView)
            .WithName("ListRoles")
            .WithSummary("角色列表（预置角色在前）")
            .Produces<List<RoleSummaryDto>>();

        roles.MapGet("/{id:guid}", async (Guid id, RoleService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.RoleView)
            .WithName("GetRole")
            .WithSummary("角色详情（功能权限、数据范围、字段权限、成员）")
            .Produces<RoleDto>();

        kernel.MapPost("/roles", async (SaveRoleRequest request, RoleService service, CancellationToken cancellationToken) =>
                (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(created => Results.Created($"{MetadataRoutes.Roles}/{created.Id}", created)))
            .RequireAuthorization()
            .RequirePermission(KernelPermissions.RoleManage)
            .WithName("CreateRole")
            .WithSummary("新增角色")
            .Produces<RoleDto>(StatusCodes.Status201Created);

        roles.MapPut("/{id:guid}", async (Guid id, SaveRoleRequest request, RoleService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.RoleManage)
            .WithName("UpdateRole")
            .WithSummary("修改角色（必须带回 version；预置角色不可改）")
            .Produces<RoleDto>();

        roles.MapDelete("/{id:guid}", async (Guid id, RoleService service, CancellationToken cancellationToken) =>
                (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.RoleManage)
            .WithName("DeleteRole")
            .WithSummary("删除角色（预置角色不可删）")
            .Produces(StatusCodes.Status204NoContent);

        roles.MapPost("/{id:guid}/copy", async (Guid id, CopyRoleRequest request, RoleService service, CancellationToken cancellationToken) =>
                (await service.CopyAsync(id, request, cancellationToken).ConfigureAwait(false))
                    .ToHttpResult(created => Results.Created($"{MetadataRoutes.Roles}/{created.Id}", created)))
            .RequirePermission(KernelPermissions.RoleManage)
            .WithName("CopyRole")
            .WithSummary("复制角色（预置角色复制后得到可修改的自建角色，不复制成员）")
            .Produces<RoleDto>(StatusCodes.Status201Created);

        roles.MapPut("/{id:guid}/users", async (Guid id, SetRoleUsersRequest request, RoleService service, CancellationToken cancellationToken) =>
                (await service.SetUsersAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.RoleManage)
            .WithName("SetRoleUsers")
            .WithSummary("设置角色成员（整体替换；预置角色不可改）")
            .Produces<RoleDto>();
    }
}

internal static class MetadataRoutes
{
    public const string Roles = "/api/kernel/roles";
}
