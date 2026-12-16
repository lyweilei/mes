using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Kernel.Attachments;
using Platform.Kernel.Jobs.Persistence;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Jobs;

/// <summary>在作业作用域内执行一个任务：认领 → 调处理器 → 写结果。租户上下文已由 <see cref="JobRunner"/> 建立。Scoped。</summary>
internal sealed partial class JobExecutor(
    JobDbContext db,
    IEnumerable<IJobHandler> handlers,
    IObjectStorage storage,
    ITenantContext tenantContext,
    IJobDispatcher dispatcher,
    IServiceProvider services,
    IOptions<JobOptions> options,
    TimeProvider timeProvider,
    ILogger<JobExecutor> logger)
{
    private const int MaxWaitForRow = 60;
    private static readonly TimeSpan _rowPollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task ExecuteAsync(Guid taskId, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("作业没有租户上下文。");
        var now = timeProvider.GetUtcNow();

        // 认领：只有待执行的任务才会开始（已取消的跳过）；进程崩溃后 Hangfire 重新投递时任务仍是执行中，允许接着重新执行
        // 提交方可能在自己的事务里提交任务（加入外层事务，作业入队时行还没提交）：记录不存在时短暂等待，而不是当作已处理
        var claimed = await ClaimAsync(taskId, now, cancellationToken).ConfigureAwait(false);
        for (var waited = 0; claimed is null && waited < MaxWaitForRow; waited++)
        {
            if (await ExistsAsync(taskId, cancellationToken).ConfigureAwait(false))
            {
                // 记录已可见：再认领一次（它可能恰好在上一次认领与存在检查之间提交）；仍认领不到才说明已取消 / 已结束
                claimed = await ClaimAsync(taskId, now, cancellationToken).ConfigureAwait(false);
                break;
            }

            await Task.Delay(_rowPollInterval, cancellationToken).ConfigureAwait(false);
            claimed = await ClaimAsync(taskId, now, cancellationToken).ConfigureAwait(false);
        }

        if (claimed is null)
        {
            return;
        }

        var handler = handlers.FirstOrDefault(candidate => string.Equals(candidate.Type, claimed.Type, StringComparison.Ordinal));
        if (handler is null)
        {
            LogHandlerMissing(logger, claimed.Type, taskId);
            await FinishAsync(taskId, tenantId, JobStatuses.Failed, null, "ui.kernel.job.error.type_unknown", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var context = new JobContext(taskId, tenantId, claimed.Payload, db, storage, timeProvider, TimeSpan.FromMilliseconds(Math.Max(options.Value.ProgressIntervalMilliseconds, 0)));
        try
        {
            await handler.ExecuteAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (JobCancelledException)
        {
            await FinishAsync(taskId, tenantId, JobStatuses.Cancelled, context, null, null, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 进程正在关闭：不写结束状态，任务保持执行中，Hangfire 在下次启动时重新投递
            throw;
        }
        catch (JobFailedException failed)
        {
            await FinishAsync(taskId, tenantId, JobStatuses.Failed, context, failed.MessageKey, JsonSerializer.Serialize(failed.Args, _json), cancellationToken).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031 // 处理器的任何异常都要变成任务的失败状态，不能让作业悬空；详情进日志，不向用户暴露
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogHandlerFailed(logger, exception, claimed.Type, taskId, tenantId);
            await FinishAsync(taskId, tenantId, JobStatuses.Failed, context, "ui.kernel.job.error.unexpected", null, cancellationToken).ConfigureAwait(false);
            return;
        }

        await FinishAsync(taskId, tenantId, JobStatuses.Succeeded, context, null, null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ClaimedTask?> ClaimAsync(Guid taskId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.ExecuteInTransactionAsync(
            async token =>
            {
                var rows = await db.Tasks
                    .Where(item => item.Id == taskId && (item.Status == JobStatuses.Pending || item.Status == JobStatuses.Running))
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(item => item.Status, JobStatuses.Running)
                        .SetProperty(item => item.StartedAt, now)
                        .SetProperty(item => item.Processed, 0L)
                        .SetProperty(item => item.Total, 0L), token).ConfigureAwait(false);
                return rows == 0
                    ? null
                    : await db.Tasks.AsNoTracking().Where(item => item.Id == taskId).Select(item => new ClaimedTask(item.Type, item.Payload)).SingleAsync(token).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

    private async Task<bool> ExistsAsync(Guid taskId, CancellationToken cancellationToken) =>
        await db.ExecuteInTransactionAsync(token => db.Tasks.AsNoTracking().AnyAsync(item => item.Id == taskId, token), cancellationToken).ConfigureAwait(false);

    private sealed record ClaimedTask(string Type, string Payload);

    private async Task FinishAsync(Guid taskId, Guid tenantId, string status, JobContext? context, string? errorKey, string? errorArgs, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var retention = options.Value.Retention;
        var expires = now + retention;
        var file = context?.ResultFile;
        var processed = context?.Processed ?? 0;
        var total = context?.Total ?? 0;
        if (status == JobStatuses.Succeeded && total > 0)
        {
            processed = total;
        }

        var result = context?.ResultJson;
        var resultKey = file?.Key;
        var resultFileName = file?.FileName;
        var resultContentType = file?.ContentType;
        long? resultSize = file?.Size;
        var finished = await db.ExecuteInTransactionAsync(
            token => db.Tasks.Where(item => item.Id == taskId && item.Status == JobStatuses.Running)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(item => item.Status, status)
                    .SetProperty(item => item.FinishedAt, now)
                    .SetProperty(item => item.ExpiresAt, expires)
                    .SetProperty(item => item.Processed, processed)
                    .SetProperty(item => item.Total, total)
                    .SetProperty(item => item.Result, result)
                    .SetProperty(item => item.ResultKey, resultKey)
                    .SetProperty(item => item.ResultFileName, resultFileName)
                    .SetProperty(item => item.ResultContentType, resultContentType)
                    .SetProperty(item => item.ResultSize, resultSize)
                    .SetProperty(item => item.ErrorKey, errorKey)
                    .SetProperty(item => item.ErrorArgs, errorArgs), token),
            cancellationToken).ConfigureAwait(false);

        if (finished == 0)
        {
            return;
        }

        try
        {
            dispatcher.ScheduleCleanup(tenantId, taskId, retention);
        }
#pragma warning disable CA1031 // 调度失败不影响任务结果；过期记录会在该租户下次提交任务时被顺带清除
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogCleanupScheduleFailed(logger, exception, taskId);
        }

        await NotifyAsync(taskId, status, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>通知提交人任务结束（尽力而为：消息失败不影响任务结果）。取消是用户自己的操作，不通知。</summary>
    private async Task NotifyAsync(Guid taskId, string status, CancellationToken cancellationToken)
    {
        if (status == JobStatuses.Cancelled || tenantContext.UserId is not { } user
            || services.GetService(typeof(INotificationService)) is not INotificationService notifications)
        {
            return;
        }

        try
        {
            await notifications.SendAsync(
                new NotificationRequest
                {
                    Recipients = [user],
                    TitleKey = status == JobStatuses.Succeeded ? "ui.kernel.notification.job_succeeded.title" : "ui.kernel.notification.job_failed.title",
                    Category = "task",
                    ObjectCode = JobTaskService.ObjectCode,
                    RecordId = taskId,
                },
                cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // 通知是附带动作
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogNotifyFailed(logger, exception, taskId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "任务类型 {Type} 没有处理器，任务 {TaskId} 标记为失败")]
    private static partial void LogHandlerMissing(ILogger logger, string type, Guid taskId);

    [LoggerMessage(Level = LogLevel.Error, Message = "任务处理器 {Type} 执行失败：任务 {TaskId}，租户 {TenantId}")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception, string type, Guid taskId, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "任务 {TaskId} 的过期清理调度失败，将在该租户下次提交任务时顺带清除")]
    private static partial void LogCleanupScheduleFailed(ILogger logger, Exception exception, Guid taskId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "任务 {TaskId} 的完成通知发送失败")]
    private static partial void LogNotifyFailed(ILogger logger, Exception exception, Guid taskId);
}
