using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.Permissions;
using Platform.Kernel.Web;

namespace Platform.Kernel.Approval;

/// <summary>
/// 审批流接口（F-K13），挂在 <c>/api/kernel/approval</c> 下。流程配置需 <c>kernel.approval.manage</c>（查看 <c>view</c>）；
/// 办理接口只要求登录，是否有权由「待办是否属于当前用户」决定。提交审批由业务模块在自己的命令里调用 <see cref="IApprovalService"/>，不提供通用接口。
/// </summary>
internal static class ApprovalEndpoints
{
    public static void MapApproval(this IEndpointRouteBuilder kernel)
    {
        var approval = kernel.MapGroup("/approval").RequireAuthorization();

        approval.MapGet("/flows", async (ApprovalFlowService service, CancellationToken cancellationToken) =>
                (await service.ListAsync(cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.ApprovalView)
            .WithName("ListApprovalFlows")
            .WithSummary("可配置审批流的对象及其流程与开关")
            .Produces<List<ApprovalFlowDto>>();

        approval.MapGet("/flows/{objectCode}", async (string objectCode, ApprovalFlowService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(objectCode, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.ApprovalView)
            .WithName("GetApprovalFlow")
            .WithSummary("单个对象的审批流")
            .Produces<ApprovalFlowDto>();

        approval.MapPut("/flows/{objectCode}", async (string objectCode, SaveApprovalFlowRequest request, ApprovalFlowService service, CancellationToken cancellationToken) =>
                (await service.SaveAsync(objectCode, request, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.ApprovalManage)
            .WithName("SaveApprovalFlow")
            .WithSummary("保存审批流与开关（只影响之后提交的审批；已保存过的流程必须带回 version）")
            .Produces<ApprovalFlowDto>();

        approval.MapGet("/tasks/todo", async (int? limit, string? cursor, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.ListTasksAsync(true, limit, cursor, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListApprovalTodo")
            .WithSummary("我的待办（新的在前；limit 默认 50、最大 200；cursor 取上一页的 nextCursor）")
            .Produces<ApprovalPage<ApprovalTaskDto>>();

        approval.MapGet("/tasks/done", async (int? limit, string? cursor, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.ListTasksAsync(false, limit, cursor, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListApprovalDone")
            .WithSummary("我的已办（新的在前；游标分页，同待办）")
            .Produces<ApprovalPage<ApprovalTaskDto>>();

        approval.MapGet("/instances/started", async (int? limit, string? cursor, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.ListStartedAsync(limit, cursor, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ListApprovalStarted")
            .WithSummary("我发起的审批（新的在前；游标分页，同待办）")
            .Produces<ApprovalPage<ApprovalInstanceSummaryDto>>();

        approval.MapGet("/instances/suspended", async (int? limit, string? cursor, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.ListSuspendedAsync(limit, cursor, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.ApprovalManage)
            .WithName("ListApprovalSuspended")
            .WithSummary("异常挂起的流程（管理员处理；最早的在前；游标分页，同待办）")
            .Produces<ApprovalPage<ApprovalInstanceSummaryDto>>();

        approval.MapPost("/instances/{id:guid}/return", async (Guid id, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.ReturnToInitiatorAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .RequirePermission(KernelPermissions.ApprovalManage)
            .WithName("ReturnApprovalToInitiator")
            .WithSummary("管理员把异常挂起的流程打回发起人，发起人修正后重新提交");

        approval.MapGet("/instances/{id:guid}", async (Guid id, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.GetAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetApprovalInstance")
            .WithSummary("审批进度（发起人、经手人或有查看权限者可见）")
            .Produces<ApprovalInstanceDto>();

        approval.MapPost("/tasks/{id:guid}/approve", async (Guid id, ApprovalActionRequest request, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.ApproveAsync(id, request.Comment, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("ApproveApprovalTask")
            .WithSummary("同意");

        approval.MapPost("/tasks/{id:guid}/reject", async (Guid id, ApprovalActionRequest request, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.RejectAsync(id, request.Comment, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("RejectApprovalTask")
            .WithSummary("驳回（回到发起人）");

        approval.MapPost("/tasks/{id:guid}/transfer", async (Guid id, TransferApprovalRequest request, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.TransferAsync(id, request.ToUserId, request.Comment, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("TransferApprovalTask")
            .WithSummary("转交给其他用户");

        approval.MapPost("/instances/{id:guid}/withdraw", async (Guid id, ApprovalService service, CancellationToken cancellationToken) =>
                (await service.WithdrawAsync(id, cancellationToken).ConfigureAwait(false)).ToHttpResult())
            .WithName("WithdrawApproval")
            .WithSummary("撤回（发起人，首节点处理前）");
    }
}
