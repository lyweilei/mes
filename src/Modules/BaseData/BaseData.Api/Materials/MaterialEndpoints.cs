using BaseData.Application.Materials;
using BaseData.Contracts.Materials;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.Materials;

/// <summary>
/// 物料接口（F-B03 简化版，BE-012），挂在模块路由组 <c>/api/basedata</c> 下。请求与响应为契约 §6 的记录数据。
/// 列表查询走内核动态列表（BE-010），导出走内核列表导出（BE-011）。
/// </summary>
internal static class MaterialEndpoints
{
    public const string Resource = "/materials";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    private const string Lookup = Resource + "/lookup";

    public static void MapMaterials(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Lookup, async (string? keyword, string? materialType, int? page, int? pageSize, MaterialService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, materialType, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialView)
            .WithName("LookupMaterials")
            .WithSummary("物料候选项（只含启用的物料；keyword 匹配编码 / 名称 / 规格，materialType 可选；attrs 带出单位精度，引用字段 lookupUrl）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, MaterialService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialView)
            .WithName("GetMaterial")
            .WithSummary("单个物料")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, MaterialService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialView)
            .WithName("QueryMaterials")
            .WithSummary("物料列表查询（筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.material）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, MaterialObject.Code)
            .RequirePermission(BaseDataPermissions.MaterialExport)
            .WithName("ExportMaterials")
            .WithSummary("导出物料（当前筛选结果，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, MaterialService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.MaterialCreate)
            .WithName("CreateMaterial")
            .WithSummary("新增物料")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, MaterialService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialUpdate)
            .WithName("UpdateMaterial")
            .WithSummary("修改物料（必须带回 version）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, MaterialService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.MaterialDelete)
            .WithName("DeleteMaterial")
            .WithSummary("删除物料")
            .Produces(StatusCodes.Status204NoContent);
    }
}
