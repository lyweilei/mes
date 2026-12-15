using BaseData.Application.Processes;
using BaseData.Contracts.Processes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Idempotency;
using Platform.Kernel.ImportExport;
using Platform.Kernel.Lists;
using Platform.Kernel.Schemas;
using Platform.Kernel.Web;

namespace BaseData.Api.Processes;

/// <summary>
/// 工序接口（F-B04，BE-209），挂在模块路由组 <c>/api/basedata</c> 下。请求与响应为契约 §6 的记录数据，
/// 报工权限（<c>reportUsers</c>）与不良品项（<c>defectItems</c>）是整单提交的明细子表；列表查询与导出走内核动态列表。
/// </summary>
internal static class ProcessEndpoints
{
    public const string Resource = "/processes";

    private const string Item = Resource + "/{id:guid}";

    private const string Query = Resource + "/query";

    private const string Export = Resource + "/export";

    private const string Lookup = Resource + "/lookup";

    /// <summary>报工用户候选（子表引用列的 <c>lookupUrl</c>）。</summary>
    private const string UserLookup = Resource + "/report-user-lookup";

    public static void MapProcesses(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Lookup, async (string? keyword, int? page, int? pageSize, ProcessService service, CancellationToken cancellationToken) =>
            (await service.LookupAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.ProcessView)
            .WithName("LookupProcesses")
            .WithSummary("工序候选项（只含启用的；keyword 匹配编号 / 名称；attrs.processingType 带出加工类型；引用字段 lookupUrl）")
            .Produces<LookupResponse>();

        endpoints.MapGet(UserLookup, async (string? keyword, int? page, int? pageSize, ProcessService service, CancellationToken cancellationToken) =>
            (await service.LookupUsersAsync(keyword, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.ProcessUpdate)
            .WithName("LookupProcessReportUsers")
            .WithSummary("工序报工用户候选（只含启用的用户；keyword 匹配姓名 / 账号；不受用户数据范围限制，只返回 ID 与姓名）")
            .Produces<LookupResponse>();

        endpoints.MapGet(Item, async (Guid id, ProcessService service, CancellationToken cancellationToken) =>
            (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.ProcessView)
            .WithName("GetProcess")
            .WithSummary("单个工序（含报工权限与不良品项子表）")
            .Produces<RecordData>();

        endpoints.MapPost(Query, async (ListQueryRequest request, ProcessService service, CancellationToken cancellationToken) =>
            (await service.QueryAsync(request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.ProcessView)
            .WithName("QueryProcesses")
            .WithSummary("工序列表查询（筛选、排序、分页；列表 Schema 见 GET /api/kernel/list-schemas/basedata.process）")
            .Produces<ListQueryResponse>()
            .WithoutIdempotency("列表查询只读，重复请求应返回当前数据（ADR 0018）");

        endpoints.MapListExport(Export, ProcessObject.Code)
            .RequirePermission(BaseDataPermissions.ProcessExport)
            .WithName("ExportProcesses")
            .WithSummary("导出工序（当前筛选结果，Excel）");

        endpoints.MapPost(Resource, async (SaveRecordRequest request, ProcessService service, CancellationToken cancellationToken) =>
            (await service.CreateAsync(request, cancellationToken).ConfigureAwait(false))
                .ToHttpResult(created => Results.Created($"/api/basedata{Resource}/{created.Id}", created)))
            .RequirePermission(BaseDataPermissions.ProcessCreate)
            .WithName("CreateProcess")
            .WithSummary("新增工序（整单提交，含 reportUsers / defectItems 子表）")
            .Produces<RecordData>(StatusCodes.Status201Created);

        endpoints.MapPut(Item, async (Guid id, SaveRecordRequest request, ProcessService service, CancellationToken cancellationToken) =>
            (await service.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.ProcessUpdate)
            .WithName("UpdateProcess")
            .WithSummary("修改工序（整单提交，必须带回 version；子表未提交视为未修改；启用 / 停用也走这里）")
            .Produces<RecordData>();

        endpoints.MapDelete(Item, async (Guid id, ProcessService service, CancellationToken cancellationToken) =>
            (await service.DeleteAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(BaseDataPermissions.ProcessDelete)
            .WithName("DeleteProcess")
            .WithSummary("删除工序（被工艺路线引用的不可删除，只能停用）")
            .Produces(StatusCodes.Status204NoContent);
    }
}
