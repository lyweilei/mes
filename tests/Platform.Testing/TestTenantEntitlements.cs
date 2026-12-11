using System.Collections.Concurrent;
using Platform.Kernel.MultiTenancy;

namespace Platform.Testing;

/// <summary>测试用的额度来源：按租户设定购买的用户数，未设定则不限制。租户 ID 每个用例都是新的，互不影响。</summary>
public sealed class TestTenantEntitlements : ITenantEntitlements
{
    private readonly ConcurrentDictionary<Guid, int> _userLimits = new();

    public void SetUserLimit(Guid tenantId, int limit) => _userLimits[tenantId] = limit;

    public Task<int?> GetUserLimitAsync(Guid tenantId, CancellationToken cancellationToken) =>
        Task.FromResult(_userLimits.TryGetValue(tenantId, out var limit) ? (int?)limit : null);
}
