namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 租户的购买额度（PRD F-O02 / F-O03）。目前只有「用户数」一项：收费按模块 + 用户数，唯一的限制项是启用用户数。
/// 租户开通（BE-402）就绪后由租户记录提供实现并替换默认实现（<see cref="ConfiguredTenantEntitlements"/>）。
/// </summary>
public interface ITenantEntitlements
{
    /// <summary>购买的启用用户数上限；<see langword="null"/> 表示不限制。</summary>
    Task<int?> GetUserLimitAsync(Guid tenantId, CancellationToken cancellationToken);
}
