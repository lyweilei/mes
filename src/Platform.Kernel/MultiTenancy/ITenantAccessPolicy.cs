namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 租户能否使用（PRD F-O07：停用的租户所有用户无法登录）。登录链路在签发令牌与续期时用它拒绝已停用 / 未开通完成的租户；
/// 实现在 <c>Platform.TenantManagement</c>（读平台层租户记录）。没有租户记录的租户（本地开发租户、测试租户）视为可用。
/// </summary>
public interface ITenantAccessPolicy
{
    /// <summary>租户是否可以登录并使用：已开启且开通完成，或没有租户记录。</summary>
    Task<bool> IsUsableAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>按工厂代码（大小写不敏感）找租户；没有这个工厂代码返回空。同一手机号属于多个租户时，登录靠它区分。默认没有工厂代码。</summary>
    Task<Guid?> FindByFactoryCodeAsync(string factoryCode, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);

    /// <summary>租户的工厂名称（开通时填写）；没有租户记录或没有填写返回空。默认没有。</summary>
    Task<string?> FindFactoryNameAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    /// <summary>租户的工厂名称、联系人与联系电话（租户记录里手工维护）；没有租户记录返回空。默认没有。</summary>
    Task<TenantFactoryProfile?> FindFactoryProfileAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult<TenantFactoryProfile?>(null);
}

/// <summary>工厂档案：打印系统变量用。没填的项为空。</summary>
public sealed record TenantFactoryProfile(string? FactoryName, string? ContactName, string? ContactPhone);

/// <summary>默认实现：全部可用。装配了租户管理（<c>AddTenantManagement</c>）后被租户记录驱动的实现替换。</summary>
internal sealed class AllowAllTenantAccessPolicy : ITenantAccessPolicy
{
    public Task<bool> IsUsableAsync(Guid tenantId, CancellationToken cancellationToken) => Task.FromResult(true);
}
