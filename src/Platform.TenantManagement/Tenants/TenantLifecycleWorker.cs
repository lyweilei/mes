using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Platform.TenantManagement.Tenants;

/// <summary>
/// 到期扫描的后台调度（BE-404）：按 <see cref="TenantManagementOptions.LifecycleSweepInterval"/> 周期调用 <see cref="TenantLifecycleService.SweepAsync"/>，
/// 提醒、自动停用与补做会话下线。间隔为 0 时不启动。每轮失败只记日志，下一轮继续。
/// </summary>
internal sealed partial class TenantLifecycleWorker(IServiceScopeFactory scopeFactory, IOptions<TenantManagementOptions> options, ILogger<TenantLifecycleWorker> logger) : BackgroundService
{
    private static readonly TimeSpan _startupDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.LifecycleSweepInterval;
        if (interval <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            // 启动后稍等再扫：让宿主先完成启动与迁移
            await Task.Delay(interval < _startupDelay ? interval : _startupDelay, stoppingToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(interval);
            do
            {
                await SweepOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 宿主停止
        }
    }

    private async Task SweepOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<TenantLifecycleService>().SweepAsync(cancellationToken).ConfigureAwait(false);
            if (result.Reminded + result.Disabled + result.SessionsRevoked > 0)
            {
                LogSwept(logger, result.Reminded, result.Disabled, result.SessionsRevoked);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSweepFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "租户到期扫描：提醒 {Reminded} 个，自动停用 {Disabled} 个，补做会话下线 {Revoked} 个")]
    private static partial void LogSwept(ILogger logger, int reminded, int disabled, int revoked);

    [LoggerMessage(Level = LogLevel.Error, Message = "租户到期扫描失败，下一轮重试")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}
