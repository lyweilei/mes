using Microsoft.AspNetCore.Http;

namespace Platform.Kernel.Web;

/// <summary>
/// 每个响应带上 <see cref="TraceIds.HeaderName"/>（方案 §8）。响应中已有该头（例如网关转发的宿主响应）时不覆盖，
/// 用户报障时看到的始终是处理请求的服务给出的追踪号。
/// </summary>
internal sealed class TraceIdMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var traceId = TraceIds.Current(context);
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.TryAdd(TraceIds.HeaderName, traceId);
            return Task.CompletedTask;
        });

        return next(context);
    }
}
