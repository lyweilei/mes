using BaseData.Application.Boms;
using BaseData.Contracts.Boms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;
using Platform.Kernel.Workflow;

namespace BaseData.Api.Boms;

/// <summary>
/// BOM 接口（F-B06，BE-211），挂在模块路由组 <c>/api/basedata</c> 下。表头 + 明细子表的整单读写是契约 §6 的记录数据（明细在 <c>values.lines</c>）；
/// 表单 Schema 见 <c>GET /api/kernel/form-schemas/basedata.bom</c>（含明细子表），列表 Schema 见 <c>GET /api/kernel/list-schemas/basedata.bom</c>。
/// </summary>
internal static class BomEndpoints
{
    public const string Resource = "/boms";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    public static void MapBoms(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Item, async (Guid id, BomService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomView)
            .WithName("GetBom")
            .WithSummary("单个 BOM（表头 + 明细行）")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, BomService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomView)
            .WithName("QueryBoms")
            .WithSummary("BOM 列表查询（只含表头；筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.bom）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapGet(Resource + "/actions", async (string? status, BomService service, CancellationToken cancellationToken) =>
            (await service.GetActionsByStatusAsync(status, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomView)
            .WithName("GetBomActionsByStatus")
            .WithSummary("当前用户在指定 BOM 状态下可执行的动作（按状态而非按记录；status 必填，未知状态返回空列表）")
            .Produces<IReadOnlyList<AvailableAction>>()
            .ExemptFromTenantIsolation("只按状态与当前用户权限返回状态机动作，不读取任何租户数据");

        endpoints.MapGet(Item + "/actions", async (Guid id, BomService service, CancellationToken cancellationToken) =>
            (await service.GetActionsAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomView)
            .WithName("GetBomActions")
            .WithSummary("当前用户在该 BOM 当前状态下可执行的动作")
            .Produces<IReadOnlyList<AvailableAction>>();

        endpoints.MapGet(Item + "/expand", async (Guid id, int? levels, string? quantity, BomService service, CancellationToken cancellationToken) =>
            (await service.ExpandAsync(id, levels, quantity, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomView)
            .WithName("ExpandBom")
            .WithSummary("多级展开（递归；子项沿各自生效的 BOM 继续；levels 缺省 10、最大 20；quantity 为根的数量基数，缺省 1）")
            .Produces<BomExpandResponse>();

        endpoints.MapGet(Resource + "/where-used/{materialId:guid}", async (Guid materialId, int? levels, string? status, int? page, int? pageSize, BomService service, CancellationToken cancellationToken) =>
            (await service.WhereUsedAsync(materialId, levels, status, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomView)
            .WithName("GetBomWhereUsed")
            .WithSummary("反查：某物料被哪些 BOM 使用（levels 缺省 1 即直接使用；大于 1 时向上沿生效 BOM 继续；status 只筛第一层）")
            .Produces<BomWhereUsedResponse>();

        endpoints.MapPost(Resource, async (SaveRecordRequest request, BomService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.BomCreate)
            .WithName("CreateBom")
            .WithSummary("新增 BOM（草稿；表头 + 明细一并提交）")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, BomService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomUpdate)
            .WithName("UpdateBom")
            .WithSummary("修改 BOM（只有草稿可改；整单提交，必须带回 version）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, BomService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomDelete)
            .WithName("DeleteBom")
            .WithSummary("删除 BOM（只有草稿可删）")
            .Produces(StatusCodes.Status204NoContent);

        endpoints.MapPost(Item + "/submit", async (Guid id, SubmitBomRequest? request, BomService service, CancellationToken cancellationToken) =>
            (await service.SubmitAsync(id, request ?? new SubmitBomRequest(), cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomSubmit)
            .WithName("SubmitBom")
            .WithSummary("提交审核：开启审批则发起审批，关闭则由有生效权限的人直接生效")
            .Produces<SubmitBomResponse>();

        endpoints.MapPost(Item + "/deactivate", async (Guid id, BomService service, CancellationToken cancellationToken) =>
            (await service.DeactivateAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.BomDeactivate)
            .WithName("DeactivateBom")
            .WithSummary("失效：已生效 → 已失效")
            .Produces<RecordData>();

        endpoints.MapPost(Item + "/versions", async (Guid id, CreateBomVersionRequest? request, BomService service, CancellationToken cancellationToken) =>
            (await service.CreateVersionAsync(id, request ?? new CreateBomVersionRequest(), cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.BomCreate)
            .WithName("CreateBomVersion")
            .WithSummary("新建版本：复制已生效 / 已失效的 BOM 为一个草稿")
            .Produces<RecordData>(StatusCodes.Status201Created);
    }
}
