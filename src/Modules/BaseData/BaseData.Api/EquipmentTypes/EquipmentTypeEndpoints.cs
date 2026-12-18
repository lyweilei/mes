using BaseData.Application.EquipmentTypes;
using BaseData.Contracts.EquipmentTypes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.EquipmentTypes;

/// <summary>设备类型接口（F-B08，BE-305），挂在模块路由组 <c>/api/basedata</c> 下。请求与响应为契约 §6 的记录数据；列表查询与导出走内核动态列表。</summary>
internal static class EquipmentTypeEndpoints
{
    public const string Resource = "/equipment-types";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    private const string Lookup = Resource + "/lookup";

    public static void MapEquipmentTypes(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, EquipmentTypeService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentTypeView)
            .WithName("LookupEquipmentTypes")
            .WithSummary("设备类型候选项（只含启用的；keyword 匹配编号 / 名称；引用字段 lookupUrl）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, EquipmentTypeService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentTypeView)
            .WithName("GetEquipmentType")
            .WithSummary("单个设备类型")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, EquipmentTypeService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentTypeView)
            .WithName("QueryEquipmentTypes")
            .WithSummary("设备类型列表查询（筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.equipment_type）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, EquipmentTypeObject.Code)
            .RequirePermission(BaseDataPermissions.EquipmentTypeExport)
            .WithName("ExportEquipmentTypes")
            .WithSummary("导出设备类型（当前筛选结果，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, EquipmentTypeService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.EquipmentTypeCreate)
            .WithName("CreateEquipmentType")
            .WithSummary("新增设备类型")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, EquipmentTypeService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentTypeUpdate)
            .WithName("UpdateEquipmentType")
            .WithSummary("修改设备类型（必须带回 version；启用 / 停用也走这里）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, EquipmentTypeService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.EquipmentTypeDelete)
            .WithName("DeleteEquipmentType")
            .WithSummary("删除设备类型（被设备引用的不可删除，只能停用）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
