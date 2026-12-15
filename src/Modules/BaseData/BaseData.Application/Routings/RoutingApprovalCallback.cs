using BaseData.Contracts.Routings;
using BaseData.Domain.Routings;
using BuildingBlocks.Errors;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Approval;

namespace BaseData.Application.Routings;

/// <summary>
/// 工艺路线审批结果的业务动作（BE-206 回调，ADR 0053）：通过 → 生效（同一版本链原生效版本失效）；驳回、撤回、打回发起人 → 回到草稿。
/// 回调在审批保存的同一个事务内执行，失败则审批整体回滚。
/// <see cref="RoutingService"/> 依赖审批服务、而审批服务依赖全部回调，直接注入会形成循环依赖（解析时死锁，见 ADR 0059 #7），因此按需从当前作用域解析。
/// </summary>
public sealed class RoutingApprovalCallback(IServiceProvider services) : IApprovalCallback
{
    private RoutingService Service => services.GetRequiredService<RoutingService>();

    public string ObjectCode => RoutingObject.Code;

    public Task<Result> OnApprovedAsync(ApprovalCallbackContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Service.ApplyApprovalResultAsync(context.RecordId, RoutingActions.Approve, cancellationToken);
    }

    public Task<Result> OnRejectedAsync(ApprovalCallbackContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Service.ApplyApprovalResultAsync(context.RecordId, RoutingActions.Reject, cancellationToken);
    }

    public Task<Result> OnWithdrawnAsync(ApprovalCallbackContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Service.ApplyApprovalResultAsync(context.RecordId, RoutingActions.Withdraw, cancellationToken);
    }
}
