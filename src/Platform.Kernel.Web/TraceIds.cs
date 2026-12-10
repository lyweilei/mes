using System.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Platform.Kernel.Web;

/// <summary>
/// 当前请求的追踪号（方案 §8「每个响应回 traceId」）：W3C <c>traceparent</c> 格式的活动 ID（docs/standards/04 §2 样例），
/// 与 ProblemDetails 的 <c>traceId</c>、响应头 <see cref="HeaderName"/> 一致；其中第二段即 Jaeger 中可检索的 trace-id。
/// </summary>
public static class TraceIds
{
    /// <summary>每个响应都带的追踪号响应头。</summary>
    public const string HeaderName = "X-Trace-Id";

    public static string Current(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return Activity.Current?.Id ?? httpContext.TraceIdentifier;
    }
}
