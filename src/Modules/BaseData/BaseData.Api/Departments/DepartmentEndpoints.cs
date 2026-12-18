using BaseData.Application.Departments;
using BaseData.Contracts.Departments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.Departments;

/// <summary>
/// 部门接口（F-B07，BE-101），挂在 <c>/api/basedata</c> 下。增删改与列表查询 / 导出是契约 §6、§7 的 Schema 记录接口；
/// <c>GET /departments</c> 保留为精简的全量列表（平铺，数据范围内），供用户页、审批流等选择器与组树使用。
/// </summary>
internal static class DepartmentEndpoints
{
    public const string Resource = "/departments";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    private const string Lookup = Resource + "/lookup";

    public static void MapDepartments(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Resource, async (DepartmentService service, CancellationToken cancellationToken) =>
            (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentView)
            .WithName("ListDepartments")
            .WithSummary("部门全量列表（精简视图，数据范围内，平铺；按 parentId 组树；供选择器使用）")
            .Produces<DepartmentListResponse>();

        endpoints.MapGet("/me/departments", async (DepartmentService service, CancellationToken cancellationToken) =>
            (await service.ListMineAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequireAuthorization()
            .WithName("ListMyDepartments")
            .WithSummary("当前用户所属的启用部门（只要登录，不要求部门查看权限）")
            .Produces<MyDepartmentListResponse>();

        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentView)
            .WithName("LookupDepartments")
            .WithSummary("部门候选项（只含启用且在数据范围内的部门；引用字段 lookupUrl：keyword / page / pageSize）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentView)
            .WithName("GetDepartment")
            .WithSummary("单个部门（数据范围之外返回 404）")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentView)
            .WithName("QueryDepartments")
            .WithSummary("部门列表查询（筛选、排序、分页；平铺，前端按 parentId 组树；只含数据范围内的部门）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, DepartmentObject.Code)
            .RequirePermission(BaseDataPermissions.DepartmentExport)
            .WithName("ExportDepartments")
            .WithSummary("导出部门（当前筛选结果，数据范围内，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.DepartmentCreate)
            .WithName("CreateDepartment")
            .WithSummary("新增部门")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentUpdate)
            .WithName("UpdateDepartment")
            .WithSummary("修改部门（必须带回 version；编码不可改；停用即 status = disabled）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, DepartmentService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DepartmentDelete)
            .WithName("DeleteDepartment")
            .WithSummary("删除部门（有下级或有用户时不可删除）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
