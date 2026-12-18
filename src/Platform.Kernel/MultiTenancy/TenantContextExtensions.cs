using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Platform.Kernel.MultiTenancy;

/// <summary>租户上下文的装配。</summary>
public static class TenantContextExtensions
{
    /// <summary>注册 Scoped 的 <see cref="ITenantContext"/> 与 <see cref="ITenantContextInitializer"/>（同一实例）。</summary>
    public static IServiceCollection AddTenantContext(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // 最小容器（单元 / 集成测试）里可能没有 IConfiguration：此时视为没有任何额度配置，即不限制
        services.TryAddSingleton<ITenantEntitlements>(provider =>
            new ConfiguredTenantEntitlements(provider.GetService<IConfiguration>() ?? new ConfigurationBuilder().Build()));
        services.TryAddSingleton<ITenantAccessPolicy, AllowAllTenantAccessPolicy>();
        services.TryAddSingleton<ITenantModules, AllModulesEnabled>();
        services.TryAddSingleton<ITenantFeatures, NoFeaturesEnabled>();
        services.TryAddScoped<TenantContext>();
        services.TryAddScoped<ITenantContext>(provider => provider.GetRequiredService<TenantContext>());
        services.TryAddScoped<ITenantContextInitializer>(provider => provider.GetRequiredService<TenantContext>());
        return services;
    }

    /// <summary>从令牌建立租户上下文。放在 <c>UseAuthentication()</c> 之后、端点之前。</summary>
    public static IApplicationBuilder UseTenantContext(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<TenantContextMiddleware>();
    }
}
