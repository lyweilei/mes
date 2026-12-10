namespace Platform.Kernel.Idempotency;

/// <summary>幂等处理的参数（ADR 0018）。</summary>
public sealed class IdempotencyOptions
{
    /// <summary>完成的请求保留多久：保留期内同一 <c>X-Request-Id</c> 重放响应，过期后视为新请求。默认 24 小时。</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// 处理中的占用多久失效：占用者崩溃、没来得及保存或放弃时，超过这一时长后同一键可以被重新占用。
    /// 必须长于任何写请求的执行时间，否则仍在执行的请求会被重复执行。默认 5 分钟。
    /// </summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>保存的响应体上限；超过时不保存（放弃占用），同一键的重复请求会重新执行。默认 1 MiB。</summary>
    public int MaxResponseBytes { get; set; } = 1024 * 1024;

    /// <summary>每次新占用时顺带清理本租户已过期记录的条数上限。默认 100。</summary>
    public int PurgeBatchSize { get; set; } = 100;
}
