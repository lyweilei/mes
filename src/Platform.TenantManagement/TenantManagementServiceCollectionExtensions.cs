using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;
using Platform.TenantManagement.ConfigPackages;
using Platform.TenantManagement.Tenants;
using Platform.TenantManagement.Usage;

namespace Platform.TenantManagement;

/// <summary>租户管理的服务装配。</summary>
public static class TenantManagementServiceCollectionExtensions
{
    /// <summary>注册租户开通服务与平台层表，并用租户记录提供的额度替换配置式默认实现。</summary>
    public static IServiceCollection AddTenantManagement(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<TenantManagementOptions>(configuration.GetSection(TenantManagementOptions.SectionName));
        services.AddSingleton(new SystemModelConfiguration(TenantManagementModel.Configure));
        services.TryAddScoped<TenantService>();
        services.TryAddScoped<BusinessLicenseStore>();
        services.TryAddScoped<TenantLifecycleService>();
        services.TryAddScoped<TenantSubscriptionService>();
        services.TryAddScoped<ConfigPackageService>();
        services.TryAddScoped<ITenantConfigPackageApplier, ConfigPackageApplier>();
        services.TryAddScoped<TenantUsageService>();
        services.AddHostedService<TenantLifecycleWorker>();
        services.AddHostedService<TenantUsageWorker>();
        services.Replace(ServiceDescriptor.Scoped<ITenantAccessPolicy, TenantAccessPolicy>());
        services.Replace(ServiceDescriptor.Scoped<ITenantEntitlements, TenantEntitlements>());
        services.TryAddScoped<TenantModulesAndFeatures>();
        services.Replace(ServiceDescriptor.Scoped<ITenantModules>(provider => provider.GetRequiredService<TenantModulesAndFeatures>()));
        services.Replace(ServiceDescriptor.Scoped<ITenantFeatures>(provider => provider.GetRequiredService<TenantModulesAndFeatures>()));
        return services;
    }
}
