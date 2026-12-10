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

    /// <summary>为每个模块建立 <c>/api/{Code}</c> 路由组，并调用其 <see cref="IAppModule.RegisterEndpoints"/>。</summary>
    public static IEndpointRouteBuilder MapAppModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var catalog = endpoints.ServiceProvider.GetRequiredService<AppModuleCatalog>();
        foreach (var module in catalog.Modules)
        {
            var group = endpoints.MapGroup($"/api/{module.Code}").WithTags(module.Code);
            module.RegisterEndpoints(group);
        }

        return endpoints;
    }
}
