using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Kernel.Modularity;

/// <summary>宿主装配业务模块的入口。</summary>
public static class AppModuleExtensions
{
    /// <summary>登记模块清单，并调用每个模块的 <see cref="IAppModule.RegisterServices"/>。</summary>
    public static IServiceCollection AddAppModules(this IServiceCollection services, IConfiguration configuration, AppModuleCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(catalog);

        services.AddSingleton(catalog);
        foreach (var module in catalog.Modules)
        {
            module.RegisterServices(services, configuration);
        }

        return services;
    }

    /// <summary>
    /// 为每个模块建立 <c>/api/{Code}</c> 路由组，并调用其 <see cref="IAppModule.RegisterEndpoints"/>。
    /// <paramref name="configureGroup"/> 在模块注册端点之前作用于路由组，宿主用它给全部模块统一加上约定（如按租户开通的模块拦截，BE-403）。
    /// </summary>
    public static IEndpointRouteBuilder MapAppModules(this IEndpointRouteBuilder endpoints, Action<RouteGroupBuilder, IAppModule>? configureGroup = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var catalog = endpoints.ServiceProvider.GetRequiredService<AppModuleCatalog>();
        foreach (var module in catalog.Modules)
        {
            var group = endpoints.MapGroup($"/api/{module.Code}").WithTags(module.Code);
            configureGroup?.Invoke(group, module);
            module.RegisterEndpoints(group);
        }

        return endpoints;
    }
}
