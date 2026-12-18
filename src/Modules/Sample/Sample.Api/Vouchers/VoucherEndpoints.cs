using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;
using Platform.Kernel.Workflow;
using Sample.Application.Vouchers;
using Sample.Contracts.Vouchers;
using Sample.Domain.Vouchers;

namespace Sample.Api.Vouchers;

/// <summary>样例单据接口（BE-408），挂在模块路由组 <c>/api/sample</c> 下。请求与响应为契约 §6 的记录数据；列表查询与导出走内核动态列表。</summary>
internal static class VoucherEndpoints
{
    public const string Resource = "/vouchers";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    public static void MapVouchers(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Item, async (Guid id, VoucherService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherView)
            .WithName("GetVoucher")
            .WithSummary("单个样例单据")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, VoucherService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherView)
            .WithName("QueryVouchers")
            .WithSummary("样例单据列表查询（筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/sample.voucher）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, VoucherObject.Code)
            .RequirePermission(SamplePermissions.VoucherExport)
            .WithName("ExportVouchers")
            .WithSummary("导出样例单据（当前筛选结果，Excel）");

        endpoints.MapGet(Item + "/actions", async (Guid id, VoucherService service, CancellationToken cancellationToken) =>
            (await service.GetActionsAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherView)
            .WithName("GetVoucherActions")
            .WithSummary("当前用户在该样例单据当前状态下可执行的动作")
            .Produces<IReadOnlyList<AvailableAction>>();

        endpoints.MapPost(Resource, async (SaveRecordRequest request, VoucherService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/sample{Resource}/{created.Id}", created)))
            .RequirePermission(SamplePermissions.VoucherCreate)
            .WithName("CreateVoucher")
            .WithSummary("新增样例单据（草稿）")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, VoucherService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherUpdate)
            .WithName("UpdateVoucher")
            .WithSummary("修改样例单据（只有草稿可改；必须带回 version；状态只经流转动作变更）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, VoucherService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherDelete)
            .WithName("DeleteVoucher")
            .WithSummary("删除样例单据（只有草稿可删）")
            .Produces(StatusCodes.Status204NoContent);

        endpoints.MapPost(Item + "/submit", async (Guid id, TransitionVoucherRequest request, VoucherService service, CancellationToken cancellationToken) =>
            (await service.FireAsync(id, VoucherActions.Submit, request.Version, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherSubmit)
            .WithName("SubmitVoucher")
            .WithSummary("提交：草稿 → 已提交")
            .Produces<RecordData>();

        endpoints.MapPost(Item + "/complete", async (Guid id, TransitionVoucherRequest request, VoucherService service, CancellationToken cancellationToken) =>
            (await service.FireAsync(id, VoucherActions.Complete, request.Version, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherComplete)
            .WithName("CompleteVoucher")
            .WithSummary("完成：已提交 → 已完成")
            .Produces<RecordData>();

        endpoints.MapPost(Item + "/cancel", async (Guid id, TransitionVoucherRequest request, VoucherService service, CancellationToken cancellationToken) =>
            (await service.FireAsync(id, VoucherActions.Cancel, request.Version, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(SamplePermissions.VoucherCancel)
            .WithName("CancelVoucher")
            .WithSummary("取消：草稿 / 已提交 → 已取消")
            .Produces<RecordData>();
    }
}
