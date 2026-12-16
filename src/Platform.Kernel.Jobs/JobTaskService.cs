using System.Text.Json;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Kernel.Attachments;
using Platform.Kernel.Errors;
using Platform.Kernel.Jobs.Domain;
using Platform.Kernel.Jobs.Persistence;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Jobs;

/// <summary>
/// 任务中心用例：提交（<see cref="IJobCenter"/>）、列表、详情、取消、删除、结果下载、过期清除。
/// 每个用户只能看到和操作自己提交的任务，别人的任务 ID 按不存在处理（同租户也是）。Scoped。
/// </summary>
internal sealed class JobTaskService(
    JobDbContext db,
    IEnumerable<IJobHandler> handlers,
    IJobDispatcher dispatcher,
    IObjectStorage storage,
    ITenantContext tenantContext,
    IOptions<JobOptions> options,
    TimeProvider timeProvider) : IJobCenter
{
    /// <summary>任务在消息中心里的对象代码（完成通知跳转任务中心用）。</summary>
    public const string ObjectCode = "kernel.job_task";

    public const int MaxPageSize = 100;

    public static readonly TimeSpan DownloadLifetime = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Type);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TitleKey);
        if (tenantContext.TenantId is not { } tenantId || tenantContext.UserId is not { } userId)
        {
            throw new InvalidOperationException("没有租户与用户上下文，不能提交后台任务。");
        }

        // 没有处理器的任务永远不会执行：提交时就报错，而不是留一条等不到结果的任务
        if (!handlers.Any(handler => string.Equals(handler.Type, request.Type, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"任务类型 {request.Type} 没有注册处理器。");
        }

        await PurgeExpiredBatchAsync(cancellationToken).ConfigureAwait(false);

        var task = JobTask.Create(
            userId,
            request.Type,
            request.TitleKey,
            JsonSerializer.Serialize(request.TitleArgs ?? new Dictionary<string, string>(), _json),
            request.ObjectCode,
            JsonSerializer.Serialize(request.Payload, _json),
            timeProvider.GetUtcNow());

        await db.ExecuteInTransactionAsync(
            async token =>
            {
                db.Tasks.Add(task);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return task.Id;
            },
            cancellationToken).ConfigureAwait(false);

        // 事务提交后再入队：作业一开始执行就要能读到任务记录
        try
        {
            dispatcher.Enqueue(tenantId, userId, task.Id);
        }
        catch
        {
            await FailEnqueueAsync(task.Id, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return task.Id;
    }

    public async Task<Result<IReadOnlyList<JobTaskDto>>> ListAsync(string? status, int? limit, Guid? beforeId, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        var take = Math.Clamp(limit ?? 30, 1, MaxPageSize);
        var now = timeProvider.GetUtcNow();
        var rows = await db.ExecuteInTransactionAsync(
            token =>
            {
                var query = db.Tasks.AsNoTracking().Where(item => item.UserId == user && (item.ExpiresAt == null || item.ExpiresAt > now));
                if (!string.IsNullOrWhiteSpace(status))
                {
                    query = query.Where(item => item.Status == status);
                }

                if (beforeId is { } cursor)
                {
                    query = query.Where(item => item.Id.CompareTo(cursor) < 0);
                }

                return query.OrderByDescending(item => item.Id).Take(take).ToListAsync(token);
            },
            cancellationToken).ConfigureAwait(false);
        return Result.Ok<IReadOnlyList<JobTaskDto>>([.. rows.Select(ToDto)]);
    }

    public async Task<Result<JobTaskDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await FindOwnAsync(id, cancellationToken).ConfigureAwait(false);
        return found.IsFailure ? found.Error : ToDto(found.Value);
    }

    /// <summary>取消：待执行的立即取消；执行中的登记取消请求，处理器在下一次上报进度时停下；已结束的返回 422。</summary>
    public async Task<Result<JobTaskDto>> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        var now = timeProvider.GetUtcNow();
        var retention = options.Value.Retention;
        var expires = now + retention;
        var outcome = await db.ExecuteInTransactionAsync(
            async token =>
            {
                var cancelledPending = await db.Tasks
                    .Where(item => item.Id == id && item.UserId == user && item.Status == JobStatuses.Pending)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(item => item.Status, JobStatuses.Cancelled)
                        .SetProperty(item => item.CancelRequested, true)
                        .SetProperty(item => item.FinishedAt, now)
                        .SetProperty(item => item.ExpiresAt, expires), token).ConfigureAwait(false);
                if (cancelledPending == 0)
                {
                    await db.Tasks
                        .Where(item => item.Id == id && item.UserId == user && item.Status == JobStatuses.Running)
                        .ExecuteUpdateAsync(set => set.SetProperty(item => item.CancelRequested, true), token).ConfigureAwait(false);
                }

                return (cancelledPending, task: await db.Tasks.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id && item.UserId == user, token).ConfigureAwait(false));
            },
            cancellationToken).ConfigureAwait(false);

        if (outcome.task is null)
        {
            return AppError.NotFound();
        }

        if (outcome.cancelledPending > 0)
        {
            dispatcher.ScheduleCleanup(outcome.task.TenantId, id, retention);
            return ToDto(outcome.task);
        }

        return JobStatuses.IsFinal(outcome.task.Status) ? new AppError(JobErrors.AlreadyFinished) : ToDto(outcome.task);
    }

    /// <summary>删除已结束的任务及其结果文件。</summary>
    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await FindOwnAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return found.Error;
        }

        if (!JobStatuses.IsFinal(found.Value.Status))
        {
            return new AppError(JobErrors.NotFinished);
        }

        await RemoveAsync(id, found.Value.ResultKey, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    public async Task<Result<JobDownloadDto>> GetDownloadAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await FindOwnAsync(id, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var task = found.Value;
        if (task.ResultKey is null || task.ResultFileName is null || task.ResultContentType is null)
        {
            return new AppError(JobErrors.NoResultFile);
        }

        var url = storage.CreateDownloadUrl(task.ResultKey, task.ResultFileName, task.ResultContentType, preview: false, DownloadLifetime);
        return new JobDownloadDto { Url = url, FileName = task.ResultFileName, ExpiresAt = timeProvider.GetUtcNow() + DownloadLifetime };
    }

    /// <summary>延迟作业调用：任务已过保留期则删除记录与结果文件；还没到期（如重新提交后延长）或已不存在则什么也不做。</summary>
    public async Task PurgeExpiredAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var expired = await db.ExecuteInTransactionAsync(
            token => db.Tasks.AsNoTracking()
                .Where(item => item.Id == id && item.ExpiresAt != null && item.ExpiresAt <= now)
                .Select(item => new { item.ResultKey })
                .SingleOrDefaultAsync(token),
            cancellationToken).ConfigureAwait(false);
        if (expired is not null)
        {
            await RemoveAsync(id, expired.ResultKey, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 顺带清除本租户已过期的任务（最多一批）：延迟清理作业没有持久化成功（调度失败、进程在结束事务提交后立刻停止）时的补偿，
    /// 不需要跨租户扫描。
    /// </summary>
    private async Task PurgeExpiredBatchAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var expired = await db.ExecuteInTransactionAsync(
            token => db.Tasks.AsNoTracking()
                .Where(item => item.ExpiresAt != null && item.ExpiresAt <= now)
                .OrderBy(item => item.ExpiresAt)
                .Take(50)
                .Select(item => new { item.Id, item.ResultKey })
                .ToListAsync(token),
            cancellationToken).ConfigureAwait(false);
        foreach (var item in expired)
        {
            await RemoveAsync(item.Id, item.ResultKey, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RemoveAsync(Guid id, string? resultKey, CancellationToken cancellationToken)
    {
        // 先删记录再删文件：记录没了用户就拿不到下载地址；文件删除失败最多留下一个无人引用的对象
        await db.ExecuteInTransactionAsync(
            token => db.Tasks.Where(item => item.Id == id).ExecuteDeleteAsync(token),
            cancellationToken).ConfigureAwait(false);
        if (resultKey is not null)
        {
            await storage.DeleteAsync(resultKey, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task FailEnqueueAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var expires = now + options.Value.Retention;
        await db.ExecuteInTransactionAsync(
            token => db.Tasks.Where(item => item.Id == id && item.Status == JobStatuses.Pending)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(item => item.Status, JobStatuses.Failed)
                    .SetProperty(item => item.ErrorKey, "ui.kernel.job.error.enqueue_failed")
                    .SetProperty(item => item.FinishedAt, now)
                    .SetProperty(item => item.ExpiresAt, expires), token),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<JobTask>> FindOwnAsync(Guid id, CancellationToken cancellationToken)
    {
        if (tenantContext.UserId is not { } user)
        {
            return AuthErrors.SessionExpired;
        }

        var now = timeProvider.GetUtcNow();
        var task = await db.ExecuteInTransactionAsync(
            token => db.Tasks.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id && item.UserId == user && (item.ExpiresAt == null || item.ExpiresAt > now), token),
            cancellationToken).ConfigureAwait(false);
        return task is null ? AppError.NotFound() : task;
    }

    private static JobTaskDto ToDto(JobTask item) => new()
    {
        Id = item.Id,
        Type = item.Type,
        TitleKey = item.TitleKey,
        TitleArgs = JsonSerializer.Deserialize<Dictionary<string, string>>(item.TitleArgs, _json) ?? [],
        ObjectCode = item.ObjectCode,
        Status = item.Status,
        Processed = item.Processed,
        Total = item.Total,
        CancelRequested = item.CancelRequested,
        Result = item.Result,
        HasResultFile = item.ResultKey is not null,
        ResultFileName = item.ResultFileName,
        ResultFileSize = item.ResultSize,
        ErrorKey = item.ErrorKey,
        ErrorArgs = item.ErrorArgs is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(item.ErrorArgs, _json),
        CreatedAt = item.CreatedAt,
        StartedAt = item.StartedAt,
        FinishedAt = item.FinishedAt,
        ExpiresAt = item.ExpiresAt,
    };
}
