namespace Platform.Gateway;

/// <summary>
/// 剥离外部请求携带的不可信头（方案 §3.2）：租户、用户等身份类自定义头，以及转发链路头。
/// 宿主只信令牌，但网关仍在入口处删掉这些头，避免将来有代码（或第三方中间件）误信它们；
/// 转发链路头（<c>X-Forwarded-*</c>、<c>Forwarded</c>）删掉后由 YARP 按真实连接重新生成，客户端无法伪造来源 IP。
/// </summary>
/// <remarks>名单写死在代码里而不放配置：放宽它属于安全变更，须经代码评审。</remarks>
internal sealed partial class UntrustedHeaderStrippingMiddleware(RequestDelegate next, ILogger<UntrustedHeaderStrippingMiddleware> logger)
{
    /// <summary>按前缀剥离（不区分大小写）。</summary>
    internal static readonly string[] Prefixes =
    [
        "X-Tenant",
        "X-User",
        "X-Mes-",
        "X-Forwarded-",
        "X-Original-",
        "X-MS-CLIENT-PRINCIPAL",
    ];

    /// <summary>按名称剥离（不区分大小写）。</summary>
    internal static readonly string[] Names =
    [
        "Forwarded",
        "X-Real-IP",
        "X-Client-IP",
        "True-Client-IP",
        "X-Remote-User",
        "X-Authenticated-User",
    ];

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Request.Headers;
        var untrusted = headers.Keys.Where(IsUntrusted).ToList();
        if (untrusted.Count > 0)
        {
            foreach (var name in untrusted)
            {
                headers.Remove(name);
            }

            LogStripped(logger, untrusted);
        }

        return next(context);
    }

    internal static bool IsUntrusted(string headerName) =>
        Names.Any(name => string.Equals(name, headerName, StringComparison.OrdinalIgnoreCase))
        || Prefixes.Any(prefix => headerName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    [LoggerMessage(Level = LogLevel.Debug, Message = "已剥离外部请求中的不可信头：{Headers}")]
    private static partial void LogStripped(ILogger logger, IReadOnlyList<string> headers);
}
