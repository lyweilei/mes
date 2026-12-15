using BaseData.Application.DefectItems;
using BaseData.Contracts.DefectItems;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.DefectItems;

/// <summary>不良品项接口（F-B11，BE-208），挂在模块路由组 <c>/api/basedata</c> 下。请求与响应为契约 §6 的记录数据；列表查询与导出走内核动态列表。</summary>
internal static class DefectItemEndpoints
{
    public const string Resource = "/defect-items";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    private const string Lookup = Resource + "/lookup";

    public static void MapDefectItems(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, DefectItemService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DefectItemView)
            .WithName("LookupDefectItems")
            .WithSummary("不良品项候选项（只含启用的；keyword 匹配编号 / 名称；引用字段 lookupUrl）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, DefectItemService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DefectItemView)
            .WithName("GetDefectItem")
            .WithSummary("单个不良品项")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, DefectItemService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DefectItemView)
            .WithName("QueryDefectItems")
            .WithSummary("不良品项列表查询（筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.defect_item）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, DefectItemObject.Code)
            .RequirePermission(BaseDataPermissions.DefectItemExport)
            .WithName("ExportDefectItems")
            .WithSummary("导出不良品项（当前筛选结果，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, DefectItemService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.DefectItemCreate)
            .WithName("CreateDefectItem")
            .WithSummary("新增不良品项")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, DefectItemService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DefectItemUpdate)
            .WithName("UpdateDefectItem")
            .WithSummary("修改不良品项（必须带回 version；启用 / 停用也走这里）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, DefectItemService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.DefectItemDelete)
            .WithName("DeleteDefectItem")
            .WithSummary("删除不良品项（被工序引用或已在报工中使用的不可删除，只能停用）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
