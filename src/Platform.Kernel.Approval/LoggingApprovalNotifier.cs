using Microsoft.Extensions.Logging;

namespace Platform.Kernel.Approval;

/// <summary>默认通知实现：只写日志。消息中心（BE-203）上线后由它的实现替换。</summary>
internal sealed partial class LoggingApprovalNotifier(ILogger<LoggingApprovalNotifier> logger) : IApprovalNotifier
{
    public Task NotifySuspendedAsync(
        string objectCode, Guid recordId, string? recordLabel, Guid instanceId, string reasonKey, IReadOnlyDictionary<string, string> reasonArgs, CancellationToken cancellationToken)
    {
        LogSuspended(logger, objectCode, recordId, instanceId, reasonKey);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "审批流程异常挂起，待管理员处理：对象 {ObjectCode}，单据 {RecordId}，流程 {InstanceId}，原因 {Reason}")]
    private static partial void LogSuspended(ILogger logger, string objectCode, Guid recordId, Guid instanceId, string reason);
}
