using BuildingBlocks.Concurrency;
using BuildingBlocks.MultiTenancy;

namespace Platform.Kernel.Idempotency.Persistence;

/// <summary>
/// 一个幂等键的记录（表 <c>kernel.idempotent_request</c>）。<see cref="ExpiresAt"/> 之前记录有效：处理中为占用租约，
/// 已完成为保留期；之后同一键视为新请求。
/// </summary>
internal sealed class IdempotentRequest : ITenantOwned, IVersioned
{
    public const string StatusPending = "pending";

    public const string StatusCompleted = "completed";

    private IdempotentRequest()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary><c>X-Request-Id</c>。</summary>
    public string RequestId { get; private set; } = null!; // EF 物化时赋值

    /// <summary>请求指纹（方法、路径、请求体的 SHA-256）。</summary>
    public string Fingerprint { get; private set; } = null!; // 同上

    public string Status { get; private set; } = null!; // 同上

    public int? StatusCode { get; private set; }

    public string? ContentType { get; private set; }

    public string? Location { get; private set; }

    public byte[]? Body { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>有效期：处理中为租约到期时间，已完成为保留期到期时间。</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    public uint Version { get; private set; }

    public bool IsCompleted => Status == StatusCompleted;

    public static IdempotentRequest Claim(IdempotencyKey key, string fingerprint, DateTimeOffset now, TimeSpan lease) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = key.UserId,
        RequestId = key.RequestId,
        Fingerprint = fingerprint,
        Status = StatusPending,
        CreatedAt = now,
        ExpiresAt = now + lease,
    };

    public bool IsLiveAt(DateTimeOffset now) => ExpiresAt > now;

    /// <summary>接管已过期的记录（上一个占用者失联，或保留期已过）。</summary>
    public void Reclaim(string fingerprint, DateTimeOffset now, TimeSpan lease)
    {
        Fingerprint = fingerprint;
        Status = StatusPending;
        StatusCode = null;
        ContentType = null;
        Location = null;
        Body = null;
        CreatedAt = now;
        ExpiresAt = now + lease;
    }

    public void Complete(IdempotentResponse response, DateTimeOffset now, TimeSpan retention)
    {
        Status = StatusCompleted;
        StatusCode = response.StatusCode;
        ContentType = response.ContentType;
        Location = response.Location;
        Body = response.Body.ToArray();
        ExpiresAt = now + retention;
    }

    public IdempotentResponse ToResponse() => new(StatusCode ?? 0, ContentType, Location, Body ?? []);
}
