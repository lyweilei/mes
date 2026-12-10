using BuildingBlocks.Concurrency;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Kernel.Idempotency.Persistence;
using Platform.Kernel.MultiTenancy;

namespace Platform.Kernel.Idempotency;

/// <summary>
/// <see cref="IIdempotencyStore"/> 的 PostgreSQL 实现（ADR 0018）：记录落在租户表 <c>kernel.idempotent_request</c>，
/// 租户由全局过滤器与 RLS 隔离、唯一索引含 <c>tenant_id</c>。并发占用由唯一索引与 <c>xmin</c> 并发令牌裁决。
/// 每次操作一个短事务，不与业务写入共用事务。
/// </summary>
internal sealed partial class PostgresIdempotencyStore(
    IdempotencyDbContext db,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    IOptions<IdempotencyOptions> options,
    ILogger<PostgresIdempotencyStore> logger) : IIdempotencyStore
{
    /// <summary>并发占用同一键时最多重试几轮（每轮重新读取记录）。</summary>
    private const int MaxClaimAttempts = 3;

    private readonly IdempotencyOptions _options = options.Value;

    public async Task<IdempotencyClaim> TryClaimAsync(IdempotencyKey key, string fingerprint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrEmpty(fingerprint);
        EnsureTenant();

        for (var attempt = 0; attempt < MaxClaimAttempts; attempt++)
        {
            db.ChangeTracker.Clear();
            try
            {
                return await db.ExecuteInTransactionAsync(token => ClaimAsync(key, fingerprint, token), cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: IdempotencyDbContext.KeyIndex,
            })
            {
                // 另一个请求刚插入了同一键：重读后按它的状态处理
            }
            catch (ConcurrencyConflictException)
            {
                // 另一个请求刚接管或清理了同一条过期记录：重读
            }
        }

        return IdempotencyClaim.InProgress;
    }

    public async Task CompleteAsync(IdempotencyKey key, string fingerprint, IdempotentResponse response, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(response);
        EnsureTenant();

        db.ChangeTracker.Clear();
        try
        {
            await db.ExecuteInTransactionAsync(
                async token =>
                {
                    if (await FindOwnedClaimAsync(key, fingerprint, token).ConfigureAwait(false) is not { } record)
                    {
                        LogClaimLost(logger, key.RequestId);
                        return;
                    }

                    record.Complete(response, timeProvider.GetUtcNow(), _options.Retention);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            LogClaimLost(logger, key.RequestId);
        }
    }

    public async Task ReleaseAsync(IdempotencyKey key, string fingerprint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        EnsureTenant();

        db.ChangeTracker.Clear();
        try
        {
            await db.ExecuteInTransactionAsync(
                async token =>
                {
                    if (await FindOwnedClaimAsync(key, fingerprint, token).ConfigureAwait(false) is { } record)
                    {
                        db.Requests.Remove(record);
                        await db.SaveChangesAsync(token).ConfigureAwait(false);
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (ConcurrencyConflictException)
        {
            LogClaimLost(logger, key.RequestId);
        }
    }

    private async Task<IdempotencyClaim> ClaimAsync(IdempotencyKey key, string fingerprint, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var existing = await FindAsync(key, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            await PurgeExpiredAsync(now, cancellationToken).ConfigureAwait(false);
            db.Requests.Add(IdempotentRequest.Claim(key, fingerprint, now, _options.LeaseDuration));
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return IdempotencyClaim.Acquired;
        }

        if (existing.IsLiveAt(now))
        {
            if (!string.Equals(existing.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                return IdempotencyClaim.Mismatch;
            }

            return existing.IsCompleted ? IdempotencyClaim.Replay(existing.ToResponse()) : IdempotencyClaim.InProgress;
        }

        // 保留期已过，或占用者失联超过租约：视为新请求
        existing.Reclaim(fingerprint, now, _options.LeaseDuration);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return IdempotencyClaim.Acquired;
    }

    /// <summary>本请求占用的、仍处于处理中的记录：指纹不同说明已被其他请求接管。</summary>
    private async Task<IdempotentRequest?> FindOwnedClaimAsync(IdempotencyKey key, string fingerprint, CancellationToken cancellationToken) =>
        await FindAsync(key, cancellationToken).ConfigureAwait(false) is { IsCompleted: false } record
            && string.Equals(record.Fingerprint, fingerprint, StringComparison.Ordinal)
            ? record
            : null;

    private Task<IdempotentRequest?> FindAsync(IdempotencyKey key, CancellationToken cancellationToken) =>
        db.Requests.SingleOrDefaultAsync(request => request.UserId == key.UserId && request.RequestId == key.RequestId, cancellationToken);

    /// <summary>顺带清理本租户的过期记录（受 RLS 约束，只删得到本租户的），不需要跨租户的后台作业。</summary>
    private Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Requests
            .Where(request => request.ExpiresAt <= now)
            .OrderBy(request => request.ExpiresAt)
            .Take(_options.PurgeBatchSize)
            .ExecuteDeleteAsync(cancellationToken);

    private void EnsureTenant()
    {
        if (!tenantContext.IsResolved)
        {
            throw new InvalidOperationException("幂等键必须属于某个租户：租户上下文尚未确定。");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "幂等占用已失效（被接管或清理），请求 {RequestId} 的结果未保存")]
    private static partial void LogClaimLost(ILogger logger, string requestId);
}
