using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 从应用层校验过的令牌（<see cref="HttpContext.User"/>）建立租户上下文，必须放在认证中间件之后。
/// 只读取已认证主体的声明，不读取任何请求头、查询参数或请求体（方案 §3.2、docs/standards/01 §5 T5）。
/// </summary>
public sealed partial class TenantContextMiddleware(RequestDelegate next, ILogger<TenantContextMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, ITenantContextInitializer initializer)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(initializer);

        var user = context.User;
        if (user.Identity?.IsAuthenticated == true && user.FindFirstValue(TenantClaimTypes.TenantId) is { } tenantClaim)
        {
            if (Guid.TryParse(tenantClaim, out var tenantId) && tenantId != Guid.Empty)
            {
                var userId = Guid.TryParse(user.FindFirstValue(TenantClaimTypes.UserId), out var parsedUserId) ? parsedUserId : (Guid?)null;
                initializer.Initialize(tenantId, userId);

                // 之后本请求的所有日志都带 TenantId / UserId，便于按租户排查（方案 §8）
                using (logger.BeginScope(new Dictionary<string, object?> { ["TenantId"] = tenantId, ["UserId"] = userId }))
                {
                    await next(context).ConfigureAwait(false);
                }

                return;
            }
            else
            {
                // 不合法的租户声明按未确定租户处理：数据层失败即关闭，查不到任何租户数据
                LogInvalidTenantClaim(logger);
            }
        }

        await next(context).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "令牌中的租户声明不是合法的 UUID，按未确定租户处理")]
    private static partial void LogInvalidTenantClaim(ILogger logger);
}
