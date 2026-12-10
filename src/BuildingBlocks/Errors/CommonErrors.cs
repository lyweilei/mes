namespace BuildingBlocks.Errors;

/// <summary>通用错误码（docs/standards/04 §5 common）。</summary>
public static class CommonErrors
{
    public static readonly ErrorCode RequestInvalid = new("common.request.invalid", ErrorKind.Invalid);

    public static readonly ErrorCode ValidationFailed = new("common.validation.failed", ErrorKind.Invalid);

    public static readonly ErrorCode NotFound = new("common.resource.not_found", ErrorKind.NotFound);

    public static readonly ErrorCode ConcurrencyConflict = new("common.concurrency.conflict", ErrorKind.Conflict);

    public static readonly ErrorCode RequestDuplicated = new("common.request.duplicated", ErrorKind.Conflict);

    /// <summary>同一 <c>X-Request-Id</c> 被用于内容不同的另一个请求（ADR 0018）。</summary>
    public static readonly ErrorCode RequestIdReused = new("common.request.id_reused", ErrorKind.BusinessRule);

    public static readonly ErrorCode RecordReferenced = new("common.record.referenced", ErrorKind.BusinessRule);

    /// <summary>参数：<c>name</c>。</summary>
    public static readonly ErrorCode RecordDisabled = new("common.record.disabled", ErrorKind.BusinessRule);

    /// <summary>参数：<c>code</c>。</summary>
    public static readonly ErrorCode CodeDuplicated = new("common.code.duplicated", ErrorKind.BusinessRule);

    public static readonly ErrorCode RateLimited = new("common.request.rate_limited", ErrorKind.RateLimited);

    /// <summary>参数：<c>traceId</c>（由内核自动填写）。</summary>
    public static readonly ErrorCode ServerError = new("common.server.error", ErrorKind.Unexpected);

    public static readonly ErrorCode DependencyUnavailable = new("common.dependency.unavailable", ErrorKind.Unavailable);
}
