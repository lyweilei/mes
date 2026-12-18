using BaseData.Application.MaterialCategories;
using BaseData.Contracts.MaterialCategories;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.MaterialCategories;

/// <summary>物料分类接口（F-B02，BE-114），挂在 <c>/api/basedata</c> 下。请求与响应为契约 §6 的记录数据；列表查询与导出走内核动态列表。</summary>
internal static class MaterialCategoryEndpoints
{
    public const string Resource = "/material-categories";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    private const string Lookup = Resource + "/lookup";

    public static void MapMaterialCategories(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryView)
            .WithName("LookupMaterialCategories")
            .WithSummary("物料分类候选项（引用字段 lookupUrl：keyword / page / pageSize）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryView)
            .WithName("GetMaterialCategory")
            .WithSummary("单个物料分类")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryView)
            .WithName("QueryMaterialCategories")
            .WithSummary("物料分类列表查询（筛选、排序、分页；平铺，前端按 parentId 组树；列表 Schema 见 GET /api/kernel/list-schemas/basedata.material_category）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, MaterialCategoryObject.Code)
            .RequirePermission(BaseDataPermissions.MaterialCategoryExport)
            .WithName("ExportMaterialCategories")
            .WithSummary("导出物料分类（当前筛选结果，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.MaterialCategoryCreate)
            .WithName("CreateMaterialCategory")
            .WithSummary("新增物料分类（编码按编码规则自动生成或手工输入）")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryUpdate)
            .WithName("UpdateMaterialCategory")
            .WithSummary("修改物料分类（必须带回 version；编码不可改；上级不能是自己或自己的下级）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, MaterialCategoryService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialCategoryDelete)
            .WithName("DeleteMaterialCategory")
            .WithSummary("删除物料分类（有子分类或物料时不可删除）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
