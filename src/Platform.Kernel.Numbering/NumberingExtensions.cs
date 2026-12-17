using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Data;
using Platform.Kernel.Modularity;
using Platform.Kernel.Numbering.Persistence;

namespace Platform.Kernel.Numbering;

/// <summary>编码规则的装配（BE-107）。</summary>
public static class NumberingExtensions
{
    /// <summary>注册编码上下文（<c>kernel</c> schema）与 <see cref="INumberingService"/>；宿主在 <c>AddKernelData</c> 与 <c>AddAppModules</c> 之后调用一次。</summary>
    public static IServiceCollection AddKernelNumbering(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddTenantDbContext<NumberingDbContext>(NumberingDbContext.SchemaName);
        services.TryAddSingleton(provider => new NumberingCatalog(provider.GetRequiredService<AppModuleCatalog>()));
        services.TryAddScoped<NumberingService>();
        services.TryAddScoped<INumberingService>(provider => provider.GetRequiredService<NumberingService>());
        services.TryAddScoped<NumberingRuleService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConfigPackageSection, NumberingConfigSection>());
        return services;
    }

    /// <summary>映射编码规则配置接口：<c>/api/kernel/numbering/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelNumbering(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapNumbering();
        return endpoints;
    }
}
