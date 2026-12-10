using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Data;
using Platform.Kernel.Idempotency.Persistence;

namespace Platform.Kernel.Idempotency;

/// <summary>幂等请求的装配（BE-014，ADR 0018）。</summary>
public static class IdempotencyExtensions
{
    /// <summary>
    /// 注册 <see cref="IIdempotencyStore"/>（PostgreSQL，表 <c>kernel.idempotent_request</c>）与参数。
    /// 宿主在 <c>AddKernelData</c> 之后调用一次。
    /// </summary>
    public static IServiceCollection AddKernelIdempotency(this IServiceCollection services, Action<IdempotencyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<IdempotencyOptions>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.AddTenantDbContext<IdempotencyDbContext>(IdempotencyDbContext.SchemaName);
        services.TryAddScoped<IIdempotencyStore, PostgresIdempotencyStore>();
        return services;
    }

    /// <summary>
    /// 幂等中间件：带 <c>X-Request-Id</c> 的写请求去重、重放。必须放在租户上下文中间件（<c>UseTenantContext</c>）与授权之后。
    /// </summary>
    public static IApplicationBuilder UseKernelIdempotency(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<IdempotencyMiddleware>();
    }
}
