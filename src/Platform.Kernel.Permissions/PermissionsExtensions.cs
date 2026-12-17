using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Data;
using Platform.Kernel.Modularity;
using Platform.Kernel.Permissions.Persistence;

namespace Platform.Kernel.Permissions;

/// <summary>权限内核的装配（BE-106）。</summary>
public static class PermissionsExtensions
{
    /// <summary>
    /// 注册权限上下文（<c>kernel</c> schema）与 <see cref="IPermissionService"/> / <see cref="IDataScopeProvider"/> /
    /// <see cref="IFieldAccessProvider"/> / <see cref="IRoleProvisioning"/>。宿主在 <c>AddKernelData</c> 与 <c>AddAppModules</c> 之后调用一次，
    /// 且需要有 <see cref="IOrganizationDirectory"/> 的实现（基础资料模块提供）。
    /// </summary>
    public static IServiceCollection AddKernelPermissions(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddTenantDbContext<PermissionsDbContext>(PermissionsDbContext.SchemaName);
        services.TryAddSingleton(provider => new PermissionCatalog(provider.GetRequiredService<AppModuleCatalog>()));
        services.TryAddScoped<PermissionEvaluator>();
        services.Replace(ServiceDescriptor.Scoped<IPermissionService>(provider => provider.GetRequiredService<PermissionEvaluator>()));
        services.Replace(ServiceDescriptor.Scoped<IDataScopeProvider>(provider => provider.GetRequiredService<PermissionEvaluator>()));
        // 元数据内核装配时注册了「不受限」的默认实现，这里替换成真实实现
        services.Replace(ServiceDescriptor.Scoped<IFieldAccessProvider>(provider => provider.GetRequiredService<PermissionEvaluator>()));
        services.TryAddScoped<IRoleDirectory>(provider => provider.GetRequiredService<PermissionEvaluator>());
        services.TryAddScoped<IRoleProvisioning, RoleProvisioning>();
        services.TryAddScoped<RoleService>();
        services.TryAddScoped<RoleConfigSection>();
        services.AddScoped<IConfigPackageSection>(provider => provider.GetRequiredService<RoleConfigSection>());
        services.TryAddScoped<IConfigRoleReferences>(provider => provider.GetRequiredService<RoleConfigSection>());
        return services;
    }

    /// <summary>映射角色与权限接口：<c>/api/kernel/roles…</c>、<c>/api/kernel/permissions/…</c>。</summary>
    public static IEndpointRouteBuilder MapKernelPermissions(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGroup("/api/kernel").WithTags("kernel").MapPermissions();
        return endpoints;
    }
}
