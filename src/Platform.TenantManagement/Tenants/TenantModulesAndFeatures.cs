using Microsoft.EntityFrameworkCore;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace Platform.TenantManagement.Tenants;

/// <summary>
/// 租户开通的模块与功能开关，取自租户记录（PRD F-O02）。没有租户记录的租户（本地开发租户、测试租户）模块不受限、没有开关开启。
/// 每个作用域（请求）内同一租户只读一次库，下一个请求重新读取，所以运营的调整即时生效。
/// </summary>
[PlatformOperation]
internal sealed class TenantModulesAndFeatures(SystemDbContext db) : ITenantModules, ITenantFeatures
{
    private readonly Dictionary<Guid, Task<(IReadOnlySet<string>? Modules, IReadOnlySet<string> Features)>> _cache = [];

    public async Task<IReadOnlySet<string>?> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken) =>
        (await LoadAsync(tenantId, cancellationToken).ConfigureAwait(false)).Modules;

    async Task<IReadOnlySet<string>> ITenantFeatures.GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken) =>
        (await LoadAsync(tenantId, cancellationToken).ConfigureAwait(false)).Features;

    private Task<(IReadOnlySet<string>? Modules, IReadOnlySet<string> Features)> LoadAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        // 作用域内缓存只存在于一个请求的生命周期里，租户标识来自调用方（令牌解析的租户上下文）
        if (!_cache.TryGetValue(tenantId, out var loading))
        {
            loading = ReadAsync(tenantId, cancellationToken);
            _cache[tenantId] = loading;
        }

        return loading;
    }

    private async Task<(IReadOnlySet<string>? Modules, IReadOnlySet<string> Features)> ReadAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var row = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new { tenant.Modules, tenant.Features })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return row is null
            ? (null, new HashSet<string>())
            : (new HashSet<string>(row.Modules, StringComparer.Ordinal), new HashSet<string>(row.Features, StringComparer.Ordinal));
    }
}
