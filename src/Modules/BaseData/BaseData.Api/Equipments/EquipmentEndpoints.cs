using BaseData.Application.Equipments;
using BaseData.Contracts.Equipments;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.Equipments;

/// <summary>设备接口（F-B08，BE-305），挂在模块路由组 <c>/api/basedata</c> 下。请求与响应为契约 §6 的记录数据；列表查询与导出走内核动态列表。</summary>
internal static class EquipmentEndpoints
{
    public const string Resource = "/equipments";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    public static void MapEquipments(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Item, async (Guid id, EquipmentService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentView)
            .WithName("GetEquipment")
            .WithSummary("单个设备")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, EquipmentService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentView)
            .WithName("QueryEquipments")
            .WithSummary("设备列表查询（筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.equipment）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, EquipmentObject.Code)
            .RequirePermission(BaseDataPermissions.EquipmentExport)
            .WithName("ExportEquipments")
            .WithSummary("导出设备（当前筛选结果，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, EquipmentService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.EquipmentCreate)
            .WithName("CreateEquipment")
            .WithSummary("新增设备")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, EquipmentService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentUpdate)
            .WithName("UpdateEquipment")
            .WithSummary("修改设备（必须带回 version；状态变更也走这里）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, EquipmentService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentDelete)
            .WithName("DeleteEquipment")
            .WithSummary("删除设备（不再使用的设备建议改状态为报废）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
