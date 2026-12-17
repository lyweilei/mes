using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.MultiTenancy;

namespace Platform.TenantManagement.Tenants;

/// <summary>
/// 租户的购买额度，取自租户记录（<c>platform.tenant.user_limit</c>，PRD F-O02），替换配置式的默认实现。
/// 没有租户记录的租户（本地开发租户、测试租户）仍按配置（<see cref="ConfiguredTenantEntitlements"/>）。
/// </summary>
[PlatformOperation]
internal sealed class TenantEntitlements(SystemDbContext db, IConfiguration configuration) : ITenantEntitlements
{
    public async Task<int?> GetUserLimitAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var purchased = await db.Set<Tenant>().AsNoTracking()
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => (int?)tenant.UserLimit)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return purchased ?? await new ConfiguredTenantEntitlements(configuration).GetUserLimitAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }
}
