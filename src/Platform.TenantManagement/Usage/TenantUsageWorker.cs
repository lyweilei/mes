using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.TenantManagement.Usage;

/// <summary>
/// 用量采集的后台调度（BE-405）：按 <see cref="TenantManagementOptions.UsageCollectInterval"/> 周期采集昨天与今天的用量；间隔为 0 时不启动。
/// 采集是幂等的整日重算，宕机错过的日子在恢复后的下一轮补齐昨天；更早的缺口可由运营接口按日补采。每轮失败只记日志。
/// </summary>
internal sealed partial class TenantUsageWorker(IServiceScopeFactory scopeFactory, IOptions<TenantManagementOptions> options, ILogger<TenantUsageWorker> logger) : BackgroundService
{
    private static readonly TimeSpan _startupDelay = TimeSpan.FromSeconds(45);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.UsageCollectInterval;
        if (interval <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            await Task.Delay(interval < _startupDelay ? interval : _startupDelay, stoppingToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(interval);
            do
            {
                await CollectOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 宿主停止
        }
    }

    private async Task CollectOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<TenantUsageService>().CollectRecentAsync(cancellationToken).ConfigureAwait(false);
            LogCollected(logger, result.Rows);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogCollectFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "租户用量采集：写入 {Rows} 行")]
    private static partial void LogCollected(ILogger logger, int rows);

    [LoggerMessage(Level = LogLevel.Error, Message = "租户用量采集失败，下一轮重试")]
    private static partial void LogCollectFailed(ILogger logger, Exception exception);
}
