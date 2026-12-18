using BaseData.Application.Units;
using BaseData.Contracts.Units;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.Units;

/// <summary>计量单位接口（F-B01，BE-113），挂在 <c>/api/basedata</c> 下。请求与响应为契约 §6 的记录数据；列表查询与导出走内核动态列表。</summary>
internal static class UnitEndpoints
{
    public const string Resource = "/units";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    private const string Lookup = Resource + "/lookup";

    public static void MapUnits(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, UnitService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitView)
            .WithName("LookupUnits")
            .WithSummary("计量单位候选项（只含启用的单位；引用字段 lookupUrl：keyword / page / pageSize）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, UnitService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitView)
            .WithName("GetUnit")
            .WithSummary("单个计量单位")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, UnitService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitView)
            .WithName("QueryUnits")
            .WithSummary("计量单位列表查询（筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.unit）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, UnitObject.Code)
            .RequirePermission(BaseDataPermissions.UnitExport)
            .WithName("ExportUnits")
            .WithSummary("导出计量单位（当前筛选结果，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, UnitService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.UnitCreate)
            .WithName("CreateUnit")
            .WithSummary("新增计量单位")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, UnitService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitUpdate)
            .WithName("UpdateUnit")
            .WithSummary("修改计量单位（必须带回 version；编码不可改；精度与取舍规则修改只影响之后的录入与计算；启用 / 停用也走这里）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, UnitService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.UnitDelete)
            .WithName("DeleteUnit")
            .WithSummary("删除计量单位（被物料使用时不可删除，请停用）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
