using Microsoft.EntityFrameworkCore;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace Platform.TenantManagement.Tenants;

/// <summary>
/// 租户能否使用，取自租户记录（PRD F-O07）：已停用的租户、开通尚未完成的租户（管理员账号已登记但租户还没准备好）都不能登录。
/// 没有租户记录的租户（本地开发租户、测试租户）视为可用。
/// </summary>
[PlatformOperation]
internal sealed class TenantAccessPolicy(SystemDbContext db) : ITenantAccessPolicy
{
    public async Task<bool> IsUsableAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var state = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => new { tenant.Status, tenant.ProvisionStatus })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return state is null || (state.Status == Tenant.ActiveStatus && state.ProvisionStatus == ProvisionStatuses.Succeeded);
    }

    public async Task<string?> FindFactoryNameAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var name = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => tenant.FactoryName)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    public async Task<TenantFactoryProfile?> FindFactoryProfileAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var tenant = await db.Set<Tenant>().AsNoTracking()
            .Where(item => item.Id == tenantId)
            .Select(item => new { item.FactoryName, item.ContactName, item.ContactPhone })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return tenant is null ? null : new TenantFactoryProfile(NullIfBlank(tenant.FactoryName), NullIfBlank(tenant.ContactName), NullIfBlank(tenant.ContactPhone));
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public async Task<Guid?> FindByFactoryCodeAsync(string factoryCode, CancellationToken cancellationToken)
    {
        var code = factoryCode.Trim().ToUpperInvariant();
        return await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.FactoryCode == code)
            .Select(tenant => (Guid?)tenant.Id)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
