using BaseData.Application.Routings;
using BaseData.Contracts.Routings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.Lists;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;
using Platform.Kernel.Workflow;

namespace BaseData.Api.Routings;

/// <summary>
/// 工艺路线接口（F-B05，BE-210），挂在模块路由组 <c>/api/basedata</c> 下。表头 + 适用物料 + 工序行的整单读写是契约 §6 的记录数据
/// （适用物料在 <c>values.materials</c>，工序行在 <c>values.steps</c>）；表单 Schema 见 <c>GET /api/kernel/form-schemas/basedata.routing</c>（含两张子表），
/// 列表 Schema 见 <c>GET /api/kernel/list-schemas/basedata.routing</c>。
/// </summary>
internal static class RoutingEndpoints
{
    public const string Resource = "/routings";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    public static void MapRoutings(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Resource + "/lookup", async (string? keyword, int? page, int? pageSize, RoutingService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingView)
            .WithName("LookupRoutings")
            .WithSummary("工艺路线候选项（只含已生效的路线；keyword 匹配编码 / 名称；引用字段 lookupUrl，如物料的默认工艺路线）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, RoutingService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingView)
            .WithName("GetRouting")
            .WithSummary("单个工艺路线（表头 + 适用物料 + 工序行）")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, RoutingService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingView)
            .WithName("QueryRoutings")
            .WithSummary("工艺路线列表查询（只含表头；筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.routing）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapGet(Resource + "/actions", async (string? status, RoutingService service, CancellationToken cancellationToken) =>
            (await service.GetActionsByStatusAsync(status, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingView)
            .WithName("GetRoutingActionsByStatus")
            .WithSummary("当前用户在指定工艺路线状态下可执行的动作（按状态而非按记录；status 必填，未知状态返回空列表）")
            .Produces<IReadOnlyList<AvailableAction>>()
            .ExemptFromTenantIsolation("只按状态与当前用户权限返回状态机动作，不读取任何租户数据");

        endpoints.MapGet(Item + "/actions", async (Guid id, RoutingService service, CancellationToken cancellationToken) =>
            (await service.GetActionsAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingView)
            .WithName("GetRoutingActions")
            .WithSummary("当前用户在该工艺路线当前状态下可执行的动作")
            .Produces<IReadOnlyList<AvailableAction>>();

        endpoints.MapGet(Item + "/versions", async (Guid id, RoutingService service, CancellationToken cancellationToken) =>
            (await service.GetVersionsAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingView)
            .WithName("GetRoutingVersions")
            .WithSummary("版本列表：该工艺路线所在版本链的全部版本（新版本在前）")
            .Produces<IReadOnlyList<RecordData>>();

        endpoints.MapGet(Resource + "/active-by-material/{materialId:guid}", async (Guid materialId, RoutingService service, CancellationToken cancellationToken) =>
            (await service.GetActiveByMaterialAsync(materialId, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingView)
            .WithName("GetActiveRoutingByMaterial")
            .WithSummary("某物料当前生效的工艺路线（同一物料同一时间只有一个；物料不存在或没有生效路线时 404）")
            .Produces<RecordData>();

        endpoints.MapPost(Resource, async (SaveRecordRequest request, RoutingService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.RoutingCreate)
            .WithName("CreateRouting")
            .WithSummary("新增工艺路线（草稿；表头、适用物料、工序行一并提交）")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, RoutingService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingUpdate)
            .WithName("UpdateRouting")
            .WithSummary("修改工艺路线（只有草稿可改；整单提交，必须带回 version）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, RoutingService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingDelete)
            .WithName("DeleteRouting")
            .WithSummary("删除工艺路线（只有草稿可删）")
            .Produces(StatusCodes.Status204NoContent);

        endpoints.MapPost(Item + "/submit", async (Guid id, SubmitRoutingRequest? request, RoutingService service, CancellationToken cancellationToken) =>
            (await service.SubmitAsync(id, request ?? new SubmitRoutingRequest(), cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingSubmit)
            .WithName("SubmitRouting")
            .WithSummary("提交审核：开启审批则发起审批，关闭则由有生效权限的人直接生效")
            .Produces<SubmitRoutingResponse>();

        endpoints.MapPost(Item + "/deactivate", async (Guid id, RoutingService service, CancellationToken cancellationToken) =>
            (await service.DeactivateAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.RoutingDeactivate)
            .WithName("DeactivateRouting")
            .WithSummary("失效：已生效 → 已失效")
            .Produces<RecordData>();

        endpoints.MapPost(Item + "/versions", async (Guid id, CreateRoutingVersionRequest? request, RoutingService service, CancellationToken cancellationToken) =>
            (await service.CreateVersionAsync(id, request ?? new CreateRoutingVersionRequest(), cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.RoutingCreate)
            .WithName("CreateRoutingVersion")
            .WithSummary("新建版本：复制已生效 / 已失效的工艺路线为一个草稿")
            .Produces<RecordData>(StatusCodes.Status201Created);
    }
}
