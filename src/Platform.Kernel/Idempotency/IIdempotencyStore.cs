namespace Platform.Kernel.Idempotency;

/// <summary>
/// 幂等请求的存储（方案 §8「幂等」，ADR 0018）：按「租户 + 用户 + <c>X-Request-Id</c>」占用一个键，执行完成后保存响应，
/// 同一键的重复请求直接重放保存的响应。由内核的幂等中间件调用，模块不直接使用。
/// </summary>
/// <remarks>
/// 租户不出现在 <see cref="IdempotencyKey"/> 中：实现必须以当前作用域的 <c>ITenantContext</c> 为键的一部分
/// （PostgreSQL 实现落在租户表上，由全局过滤器与 RLS 隔离；将来的缓存实现要用内核的租户前缀键），租户未确定时拒绝调用。
/// 一个请求的三次调用依次为：<see cref="TryClaimAsync"/> → <see cref="CompleteAsync"/> 或 <see cref="ReleaseAsync"/>。
/// </remarks>
public interface IIdempotencyStore
{
    /// <summary>
    /// 尝试占用键。键不存在或已过期时占用成功（<see cref="IdempotencyClaim.Acquired"/>）；否则按已有记录返回
    /// 重放（<see cref="IdempotencyClaim.Replay"/>）、处理中（<see cref="IdempotencyClaim.InProgress"/>）或内容不一致（<see cref="IdempotencyClaim.Mismatch"/>）。
    /// </summary>
    /// <param name="key">用户 + 请求标识。</param>
    /// <param name="fingerprint">请求指纹（方法、路径、请求体的摘要）：同一键只能用于同一个请求。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<IdempotencyClaim> TryClaimAsync(IdempotencyKey key, string fingerprint, CancellationToken cancellationToken);

    /// <summary>保存占用者的响应，此后同一键的请求在保留期内重放它。占用已失效（被接管或清理）时忽略。</summary>
    Task CompleteAsync(IdempotencyKey key, string fingerprint, IdempotentResponse response, CancellationToken cancellationToken);

    /// <summary>放弃占用（执行失败、响应不宜保存），同一键的下一个请求会重新执行。占用已失效时忽略。</summary>
    Task ReleaseAsync(IdempotencyKey key, string fingerprint, CancellationToken cancellationToken);
}

/// <summary>幂等键（不含租户，见 <see cref="IIdempotencyStore"/>）。</summary>
/// <param name="UserId">当前用户：不同用户即使用了同一个请求标识也互不影响，也拿不到对方的响应。</param>
/// <param name="RequestId">请求头 <c>X-Request-Id</c> 的值。</param>
public sealed record IdempotencyKey(Guid UserId, string RequestId);

/// <summary>保存并重放的响应。</summary>
/// <param name="StatusCode">HTTP 状态码。</param>
/// <param name="ContentType">响应的 <c>Content-Type</c>；无响应体时为 <see langword="null"/>。</param>
/// <param name="Location">响应的 <c>Location</c>（新建接口）；没有时为 <see langword="null"/>。</param>
/// <param name="Body">响应体。</param>
public sealed record IdempotentResponse(int StatusCode, string? ContentType, string? Location, ReadOnlyMemory<byte> Body);

/// <summary><see cref="IIdempotencyStore.TryClaimAsync"/> 的结果。</summary>
public abstract record IdempotencyClaim
{
    private IdempotencyClaim()
    {
    }

    /// <summary>占用成功：执行请求，再保存或放弃。</summary>
    public static IdempotencyClaim Acquired { get; } = new AcquiredClaim();

    /// <summary>同一请求正在处理（另一个实例或线程），返回 409 <c>common.request.duplicated</c>。</summary>
    public static IdempotencyClaim InProgress { get; } = new InProgressClaim();

    /// <summary>同一键已用于内容不同的请求，返回 422 <c>common.request.id_reused</c>。</summary>
    public static IdempotencyClaim Mismatch { get; } = new MismatchClaim();

    /// <summary>同一请求已完成：重放保存的响应。</summary>
    public static IdempotencyClaim Replay(IdempotentResponse response) => new ReplayClaim(response);

    /// <summary>占用成功。</summary>
    public sealed record AcquiredClaim : IdempotencyClaim;

    /// <summary>处理中。</summary>
    public sealed record InProgressClaim : IdempotencyClaim;

    /// <summary>内容不一致。</summary>
    public sealed record MismatchClaim : IdempotencyClaim;

    /// <summary>已完成，可重放。</summary>
    public sealed record ReplayClaim(IdempotentResponse Response) : IdempotencyClaim;
}
