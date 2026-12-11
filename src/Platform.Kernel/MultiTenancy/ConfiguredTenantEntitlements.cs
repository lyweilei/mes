using Microsoft.Extensions.Configuration;

namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 默认的额度来源：读配置，供租户开通（BE-402）之前的开发与测试使用。<c>Tenancy:UserLimits:{租户ID}</c> 优先，其次 <c>Tenancy:UserLimit</c>（所有租户），
/// 都没有配置则不限制。配置值必须是非负整数，否则启动后第一次使用时抛出，免得静默放开限制。
/// </summary>
public sealed class ConfiguredTenantEntitlements(IConfiguration configuration) : ITenantEntitlements
{
    public Task<int?> GetUserLimitAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var configured = configuration[$"Tenancy:UserLimits:{tenantId}"] ?? configuration["Tenancy:UserLimit"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return Task.FromResult<int?>(null);
        }

        return int.TryParse(configured, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var limit)
            ? Task.FromResult<int?>(limit)
            : throw new InvalidOperationException($"配置的用户数上限必须是非负整数：{configured}");
    }
}
