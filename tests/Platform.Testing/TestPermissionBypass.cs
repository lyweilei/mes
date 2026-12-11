using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Platform.Kernel.Permissions;

namespace Platform.Testing;

/// <summary>
/// 测试宿主里的权限开关：默认放行一切（功能权限全有、数据范围全部、字段不受限），让大量与权限无关的接口测试不必先建角色；
/// 请求带 <see cref="EnforceHeader"/> 时才交给真实的权限内核（BE-106），权限专项测试用 <see cref="MesHostFactory{TEntryPoint}.CreateTenantClient"/> 的
/// <c>enforcePermissions</c> 参数打开。只注册在测试宿主中。
/// </summary>
public static class TestPermissionBypass
{
    /// <summary>带此请求头（值 <c>true</c>）的请求使用真实权限计算。</summary>
    public const string EnforceHeader = "X-Test-Enforce-Permissions";

    /// <summary>在测试宿主的服务集合里装上开关；没有装配权限内核的宿主不受影响。</summary>
    public static void Install(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        Replace<IPermissionService>(services, (real, enforced) => new TogglePermissionService(real, enforced));
        Replace<IDataScopeProvider>(services, (real, enforced) => new ToggleDataScopeProvider(real, enforced));
        Replace<IFieldAccessProvider>(services, (real, enforced) => new ToggleFieldAccessProvider(real, enforced));
    }

    private static void Replace<TService>(IServiceCollection services, Func<Func<TService>, Func<bool>, TService> create)
        where TService : class
    {
        if (services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(TService)) is not { } original)
        {
            return; // 这个宿主没有装配权限内核
        }

        if (original.ImplementationFactory is not { } factory)
        {
            throw new InvalidOperationException($"{typeof(TService).Name} 应以工厂方式注册，测试宿主才能替换它。");
        }

        services.Remove(original);
        services.AddScoped<TService>(provider =>
        {
            var accessor = provider.GetRequiredService<IHttpContextAccessor>();
            return create(() => (TService)factory(provider), () => IsEnforced(accessor));
        });
    }

    private static bool IsEnforced(IHttpContextAccessor accessor) =>
        accessor.HttpContext?.Request.Headers[EnforceHeader].ToString() == "true";

    private sealed class TogglePermissionService(Func<IPermissionService> real, Func<bool> enforced) : IPermissionService
    {
        public Task<EffectivePermissions> GetAsync(CancellationToken cancellationToken) =>
            enforced() ? real().GetAsync(cancellationToken) : Task.FromResult(new EffectivePermissions(true, new HashSet<string>()));
    }

    private sealed class ToggleDataScopeProvider(Func<IDataScopeProvider> real, Func<bool> enforced) : IDataScopeProvider
    {
        public Task<DataScope> GetAsync(string objectCode, CancellationToken cancellationToken) =>
            enforced() ? real().GetAsync(objectCode, cancellationToken) : Task.FromResult(DataScope.Everything);
    }

    private sealed class ToggleFieldAccessProvider(Func<IFieldAccessProvider> real, Func<bool> enforced) : IFieldAccessProvider
    {
        public Task<FieldAccess> GetAsync(string objectCode, CancellationToken cancellationToken) =>
            enforced() ? real().GetAsync(objectCode, cancellationToken) : Task.FromResult(FieldAccess.Unrestricted);
    }
}
