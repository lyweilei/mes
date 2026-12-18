using BuildingBlocks.Diagnostics;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Kernel.Errors;
using Platform.Kernel.Web;

namespace Platform.Identity.Operators;

/// <summary>
/// 运营令牌只能用在 <c>/ops-api</c>：运营账号无权访问租户业务数据（PRD F-A08）。
/// 令牌里本来就没有 <c>tenant_id</c>（租户数据层因此查不到数据），这里再在入口处明确拒绝，作为第二道防线，
/// 避免日后某个租户接口不按租户取数时被运营令牌打穿。放在认证之后、租户上下文之前。
/// </summary>
internal sealed class OperatorBoundaryMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.User.Identity?.IsAuthenticated == true
            && context.User.HasClaim(claim => claim.Type == OperatorClaimTypes.Role)
            && !context.Request.Path.StartsWithSegments(OperatorEndpoints.RoutePrefix, StringComparison.OrdinalIgnoreCase))
        {
            await new AppError(PermErrors.FunctionDenied).ToHttpResult().ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }
}

/// <summary>运营令牌边界的装配。</summary>
public static class OperatorBoundaryExtensions
{
    /// <summary>运营令牌访问 <c>/ops-api</c> 以外的路径一律 403。须放在 <c>UseAuthentication</c> 之后、<c>UseTenantContext</c> 之前。</summary>
    public static IApplicationBuilder UseOperatorBoundary(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<OperatorBoundaryMiddleware>();
    }
}

/// <summary>
/// 部署时初始化首个超级管理员（PRD F-A08）：配置 <c>Identity:Operators:InitialSuperAdminPhone</c> 后，
/// 启动时若还没有任何超级管理员就创建一个；之后的运营账号由超级管理员在运营后台新增。幂等。
/// </summary>
internal sealed partial class OperatorSeedService(
    IServiceScopeFactory scopes, IOptions<PlatformIdentityOptions> options, ILogger<OperatorSeedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value.Operators;
        if (string.IsNullOrWhiteSpace(settings.InitialSuperAdminPhone))
        {
            return;
        }

        var phone = PhoneNumber.Normalize(settings.InitialSuperAdminPhone)
            ?? throw new InvalidOperationException("Identity:Operators:InitialSuperAdminPhone 须为 11 位手机号。");
        var name = string.IsNullOrWhiteSpace(settings.InitialSuperAdminName) ? "admin" : settings.InitialSuperAdminName.Trim();

        await using var scope = scopes.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<OperatorAccountStore>()
            .EnsureInitialSuperAdminAsync(phone, name, cancellationToken).ConfigureAwait(false);
        if (created)
        {
            var masked = SensitiveData.MaskPhone(phone);
            LogCreated(logger, masked);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "已初始化首个超级管理员 {Phone}")]
    private static partial void LogCreated(ILogger logger, string phone);
}
