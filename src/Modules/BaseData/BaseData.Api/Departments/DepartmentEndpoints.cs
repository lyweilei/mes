using BaseData.Application.Departments;
using BaseData.Contracts.Departments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Web;

namespace BaseData.Api.Departments;

/// <summary>
/// 部门接口（F-B07，BE-101），挂在 <c>/api/basedata</c> 下。父级、负责人是引用字段，内核 Schema 暂不支持预置引用字段（BE-110），
/// 因此用带类型的 DTO 而不是 Schema 记录（ADR 0025）。列表是租户的全部部门（平铺），前端按 <c>parentId</c> 组树。
/// </summary>
internal static class DepartmentEndpoints
{
    public const string Resource = "/departments";

    private const string Item = Resource + "/{id:guid}";

    public static void MapDepartments(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Resource, async (DepartmentService service, CancellationToken cancellationToken) =>
            (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentView)
            .WithName("ListDepartments")
            .WithSummary("部门列表（全部部门，平铺；按 parentId 组树）")
            .Produces<DepartmentListResponse>();

        endpoints.MapGet("/me/departments", async (DepartmentService service, CancellationToken cancellationToken) =>
            (await service.ListMineAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequireAuthorization()
            .WithName("ListMyDepartments")
            .WithSummary("当前用户所属的启用部门（只要登录，不要求部门查看权限）")
            .Produces<MyDepartmentListResponse>();

        endpoints.MapGet(Item, async (Guid id, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentView)
            .WithName("GetDepartment")
            .WithSummary("单个部门")
            .Produces<DepartmentDto>();

        endpoints.MapPost(Resource, async (SaveDepartmentRequest request, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.DepartmentCreate)
            .WithName("CreateDepartment")
            .WithSummary("新增部门")
            .Produces<DepartmentDto>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveDepartmentRequest request, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentUpdate)
            .WithName("UpdateDepartment")
            .WithSummary("修改部门（必须带回 version；编码不可改；停用即 isEnabled = false）")
            .Produces<DepartmentDto>();

        endpoints.MapDelete(Item, async (Guid id, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentDelete)
            .WithName("DeleteDepartment")
            .WithSummary("删除部门（有下级或有用户时不可删除）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
