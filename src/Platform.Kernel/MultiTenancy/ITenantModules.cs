namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 租户开通了哪些业务模块（PRD F-O02：未开通的模块菜单不显示，接口拒绝访问；加购后即时可用）。
/// 实现在 <c>Platform.TenantManagement</c>（读平台层租户记录）；没有租户记录的租户（本地开发租户、测试租户）不受限。
/// </summary>
public interface ITenantModules
{
    /// <summary>租户已开通的模块代码；<see langword="null"/> 表示不限制（没有租户记录）。</summary>
    Task<IReadOnlySet<string>?> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>租户开通模块的便捷判断。</summary>
public static class TenantModulesExtensions
{
    /// <summary>模块是否已为租户开通；不限制时恒为真。</summary>
    public static async Task<bool> IsEnabledAsync(this ITenantModules modules, Guid tenantId, string moduleCode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var enabled = await modules.GetEnabledAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return enabled is null || enabled.Contains(moduleCode);
    }
}

/// <summary>默认实现：全部模块可用。装配了租户管理（<c>AddTenantManagement</c>）后被租户记录驱动的实现替换。</summary>
internal sealed class AllModulesEnabled : ITenantModules
{
    public Task<IReadOnlySet<string>?> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlySet<string>?>(null);
}

/// <summary>
/// 功能开关（PRD F-O02：按租户设置，用于灰度新功能，与收费无关）。开关是字符串键，租户的开启集合由运营设置；
/// 业务代码读取 <see cref="GetEnabledAsync"/> 判断，前端经 <c>GET /api/kernel/features</c> 取得当前租户已开启的键。
/// </summary>
public interface ITenantFeatures
{
    /// <summary>租户已开启的功能开关键；没有租户记录或没有开启任何开关时为空。</summary>
    Task<IReadOnlySet<string>> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>默认实现：没有开关开启。</summary>
internal sealed class NoFeaturesEnabled : ITenantFeatures
{
    public Task<IReadOnlySet<string>> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
}
