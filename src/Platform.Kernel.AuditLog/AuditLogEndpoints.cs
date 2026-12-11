using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.AuditLog;

/// <summary>操作日志查询接口（F-K10），挂在 <c>/api/kernel/audit-logs</c> 下，需 <c>kernel.audit.view</c>。日志只读：没有任何写入、修改、删除接口。</summary>
internal static class AuditLogEndpoints
{
    public static void MapAuditLogs(this IEndpointRouteBuilder kernel)
    {
        var logs = kernel.MapGroup("/audit-logs").RequireAuthorization();

        logs.MapGet(
                "",
                async (
                    string? category, string? action, string? objectCode, Guid? userId, DateTimeOffset? from, DateTimeOffset? to,
                    string? keyword, int? page, int? pageSize, AuditLogService service, CancellationToken cancellationToken) =>
                (await service.SearchAsync(
                    new AuditLogFilter { Category = category, Action = action, ObjectCode = objectCode, UserId = userId, From = from, To = to, Keyword = keyword, Page = page, PageSize = pageSize },
                    cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.AuditView)
            .WithName("SearchAuditLogs")
            .WithSummary("全局操作日志查询（登录、权限变更、配置变更、删除、导入导出、业务数据变更；时间倒序分页）")
            .Produces<AuditLogPage>();

        logs.MapGet(
                "/records/{objectCode}/{recordId:guid}",
                async (string objectCode, Guid recordId, int? page, int? pageSize, AuditLogService service, CancellationToken cancellationToken) =>
                (await service.RecordHistoryAsync(objectCode, recordId, page, pageSize, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.AuditView)
            .WithName("GetRecordAuditLogs")
            .WithSummary("单据详情的变更记录（某条记录的日志，时间倒序分页）")
            .Produces<AuditLogPage>();
    }
}
