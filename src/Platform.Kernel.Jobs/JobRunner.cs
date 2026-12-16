using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Jobs;

/// <summary>
/// 作业入口（Hangfire 调用）：用作业参数里的租户与用户建立新的服务作用域和租户上下文，再交给 <see cref="JobExecutor"/>（T7）。
/// 失败由执行器写入任务记录，这里不让 Hangfire 重试：重试会让导入等非幂等任务重复执行，用户可在任务中心重新提交。
/// </summary>
public sealed class JobRunner(IServiceScopeFactory scopes)
{
    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(Guid tenantId, Guid userId, Guid taskId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, userId);
        await scope.ServiceProvider.GetRequiredService<JobExecutor>().ExecuteAsync(taskId, cancellationToken).ConfigureAwait(false);
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task CleanupAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextInitializer>().Initialize(tenantId, null);
        await scope.ServiceProvider.GetRequiredService<JobTaskService>().PurgeExpiredAsync(taskId, cancellationToken).ConfigureAwait(false);
    }
}
