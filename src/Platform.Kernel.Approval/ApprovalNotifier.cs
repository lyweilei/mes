using Microsoft.Extensions.Logging;
using Platform.Kernel.Messaging;
using Platform.Kernel.Permissions;

namespace Platform.Kernel.Approval;

/// <summary>
/// 审批通知（F-K13、F-K12）：异常挂起通知租户管理员，新待办通知审批人，都写入站内消息中心并实时推送。
/// 通知失败只记日志，不影响审批本身。
/// </summary>
internal sealed partial class ApprovalNotifier(INotificationService notifications, IRoleDirectory roles, ILogger<ApprovalNotifier> logger) : IApprovalNotifier
{
    public const string Category = "approval";

    public async Task NotifySuspendedAsync(
        string objectCode, Guid recordId, string? recordLabel, Guid instanceId, string reasonKey, IReadOnlyDictionary<string, string> reasonArgs, CancellationToken cancellationToken)
    {
        LogSuspended(logger, objectCode, recordId, instanceId, reasonKey);
        var admins = await roles.GetPresetRoleUserIdsAsync(PresetRoles.Admin, cancellationToken).ConfigureAwait(false);
        var args = new Dictionary<string, string>(reasonArgs, StringComparer.Ordinal)
        {
            ["object"] = objectCode,
            ["record"] = recordLabel ?? string.Empty,
            ["reasonKey"] = $"ui.kernel.approval.reason.{reasonKey}",
        };
        await SafeSendAsync(new NotificationRequest
        {
            Recipients = admins,
            TitleKey = "ui.kernel.notification.approval_suspended.title",
            BodyKey = "ui.kernel.notification.approval_suspended.body",
            Args = args,
            Category = Category,
            ObjectCode = objectCode,
            RecordId = recordId,
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task NotifyTodoAsync(string objectCode, Guid recordId, string? recordLabel, IReadOnlyCollection<Guid> assignees, CancellationToken cancellationToken) =>
        SafeSendAsync(new NotificationRequest
        {
            Recipients = assignees,
            TitleKey = "ui.kernel.notification.approval_todo.title",
            BodyKey = "ui.kernel.notification.approval_todo.body",
            Args = new Dictionary<string, string>(StringComparer.Ordinal) { ["object"] = objectCode, ["record"] = recordLabel ?? string.Empty },
            Category = Category,
            ObjectCode = objectCode,
            RecordId = recordId,
        }, cancellationToken);

    private async Task SafeSendAsync(NotificationRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await notifications.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // 通知失败不能让已提交的审批操作失败；错误已记录
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogSendFailed(logger, exception, request.TitleKey);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "审批流程异常挂起，待管理员处理：对象 {ObjectCode}，单据 {RecordId}，流程 {InstanceId}，原因 {Reason}")]
    private static partial void LogSuspended(ILogger logger, string objectCode, Guid recordId, Guid instanceId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "审批站内消息发送失败：{TitleKey}")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string titleKey);
}
