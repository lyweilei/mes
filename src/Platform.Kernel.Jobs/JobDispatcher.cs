using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Kernel.Jobs;

/// <summary>把任务交给后台执行器。参数只有租户、用户与任务 ID（T7）：作业开始时据此重建租户上下文，不携带业务数据。</summary>
internal interface IJobDispatcher
{
    void Enqueue(Guid tenantId, Guid userId, Guid taskId);

    /// <summary>结束后 <paramref name="delay"/> 清除任务记录与结果文件。</summary>
    void ScheduleCleanup(Guid tenantId, Guid taskId, TimeSpan delay);
}

/// <summary>Hangfire 实现：作业持久化在 <c>hangfire</c> schema，进程重启后继续执行。</summary>
internal sealed class HangfireJobDispatcher(IBackgroundJobClient client) : IJobDispatcher
{
    public void Enqueue(Guid tenantId, Guid userId, Guid taskId) =>
        client.Enqueue<JobRunner>(runner => runner.RunAsync(tenantId, userId, taskId, CancellationToken.None));

    public void ScheduleCleanup(Guid tenantId, Guid taskId, TimeSpan delay) =>
        client.Schedule<JobRunner>(runner => runner.CleanupAsync(tenantId, taskId, CancellationToken.None), delay);
}

/// <summary>进程内直接执行（测试与生成 OpenAPI 文档的宿主）：不持久化，不做延迟清理。</summary>
internal sealed partial class InlineJobDispatcher(IServiceScopeFactory scopes, ILogger<InlineJobDispatcher> logger) : IJobDispatcher
{
    public void Enqueue(Guid tenantId, Guid userId, Guid taskId) =>
        _ = Task.Run(async () =>
        {
            try
            {
                await new JobRunner(scopes).RunAsync(tenantId, userId, taskId, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // 后台任务的异常不能带崩进程；执行器已把失败写进任务记录
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogInlineFailed(logger, exception, taskId);
            }
        });

    public void ScheduleCleanup(Guid tenantId, Guid taskId, TimeSpan delay)
    {
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "进程内任务 {TaskId} 执行失败")]
    private static partial void LogInlineFailed(ILogger logger, Exception exception, Guid taskId);
}
