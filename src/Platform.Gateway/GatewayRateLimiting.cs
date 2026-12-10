using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;

namespace Platform.Gateway;

/// <summary>一个维度的固定窗口配额。</summary>
public sealed class RateLimitQuota
{
    /// <summary>窗口内允许的请求数。</summary>
    public int PermitLimit { get; set; }

    /// <summary>窗口长度。</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);

    internal FixedWindowRateLimiterOptions ToLimiterOptions() => new()
    {
        PermitLimit = PermitLimit,
        Window = Window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}

/// <summary>网关限流配置（配置节 <c>Gateway:RateLimiting</c>，方案 §11「接口滥用」）。</summary>
public sealed class GatewayRateLimitOptions
{
    public const string SectionName = "Gateway:RateLimiting";

    public bool Enabled { get; set; } = true;

    /// <summary>同一租户全部用户合计。</summary>
    public RateLimitQuota PerTenant { get; set; } = new() { PermitLimit = 6000 };

    /// <summary>同一用户（租户 + 用户 ID）。</summary>
    public RateLimitQuota PerUser { get; set; } = new() { PermitLimit = 600 };

    /// <summary>未登录（或令牌无效）的请求按来源 IP：车间多人共用出口 IP 集中登录，不宜过低。</summary>
    public RateLimitQuota PerClientIp { get; set; } = new() { PermitLimit = 300 };
}

/// <summary>
/// 按租户 / 用户限流（ADR 0014）：已认证请求同时受「租户」与「用户」两个配额约束（链式），未认证请求按来源 IP。
/// 分区键只取网关校验过的令牌声明，不读任何请求头。超限返回 429 <c>common.request.rate_limited</c> + <c>Retry-After</c>。
/// </summary>
public static partial class GatewayRateLimiting
{
    public static IServiceCollection AddGatewayRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<GatewayRateLimitOptions>()
            .Bind(configuration.GetSection(GatewayRateLimitOptions.SectionName))
            .Validate(options => IsValid(options.PerTenant) && IsValid(options.PerUser) && IsValid(options.PerClientIp), "限流配额的 PermitLimit、Window 必须大于 0。")
            .ValidateOnStart();

        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>()
            .Configure<IOptionsMonitor<GatewayRateLimitOptions>>((options, monitor) =>
            {
                // 配额在分区创建时读取：改配置后新的分区（空闲回收后重建的分区）按新值生效，不需重启
                options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                    PartitionedRateLimiter.Create<HttpContext, string>(context => TenantPartition(context, monitor)),
                    PartitionedRateLimiter.Create<HttpContext, string>(context => CallerPartition(context, monitor)));
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.OnRejected = OnRejectedAsync;
            });
        return services;
    }

    private static bool IsValid(RateLimitQuota quota) => quota.PermitLimit > 0 && quota.Window > TimeSpan.Zero;

    private static RateLimitPartition<string> TenantPartition(HttpContext context, IOptionsMonitor<GatewayRateLimitOptions> monitor)
    {
        var options = monitor.CurrentValue;
        if (!options.Enabled || TenantOf(context.User) is not { } tenantId)
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        return RateLimitPartition.GetFixedWindowLimiter("tenant:" + tenantId, _ => monitor.CurrentValue.PerTenant.ToLimiterOptions());
    }

    private static RateLimitPartition<string> CallerPartition(HttpContext context, IOptionsMonitor<GatewayRateLimitOptions> monitor)
    {
        var options = monitor.CurrentValue;
        if (!options.Enabled)
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        if (UserOf(context.User) is { } userId)
        {
            var key = TenantOf(context.User) is { } tenantId ? $"user:{tenantId}:{userId}" : "user:" + userId;
            return RateLimitPartition.GetFixedWindowLimiter(key, _ => monitor.CurrentValue.PerUser.ToLimiterOptions());
        }

        // 连接地址：网关是对外入口，外部的 X-Forwarded-For 已被剥离，不可伪造
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter("ip:" + ip, _ => monitor.CurrentValue.PerClientIp.ToLimiterOptions());
    }

    private static string? TenantOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? user.FindFirstValue(TenantClaimTypes.TenantId) : null;

    private static string? UserOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? user.FindFirstValue(TenantClaimTypes.UserId) : null;

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            httpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        var logger = httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(GatewayRateLimiting));
        LogRejected(logger, TenantOf(httpContext.User), httpContext.Request.Path);

        await new ErrorHttpResult(CommonErrors.RateLimited).ExecuteAsync(httpContext).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "网关限流拒绝请求：租户 {TenantId}，路径 {Path}")]
    private static partial void LogRejected(ILogger logger, string? tenantId, PathString path);
}
