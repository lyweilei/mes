using Microsoft.AspNetCore.Builder;

namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 标注不访问租户数据、因而不需要跨租户回归用例的端点（如健康检查）。
/// 其余每个端点都必须被 <c>tests/TenantIsolation.Tests</c> 的用例覆盖，否则 CI 失败（docs/standards/01 §5 T10）。
/// </summary>
/// <remarks>新增豁免必须写明理由，评审时逐条确认（docs/standards/03）。</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class TenantIsolationExemptAttribute : Attribute
{
    public TenantIsolationExemptAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <summary>为什么这个端点不需要跨租户回归。</summary>
    public string Reason { get; }
}

/// <summary>端点豁免的装配扩展。</summary>
public static class TenantIsolationExemptExtensions
{
    /// <summary>声明端点不访问租户数据，不需要跨租户回归用例。<paramref name="reason"/> 必填。</summary>
    public static TBuilder ExemptFromTenantIsolation<TBuilder>(this TBuilder builder, string reason)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var metadata = new TenantIsolationExemptAttribute(reason);
        builder.Add(endpoint => endpoint.Metadata.Add(metadata));
        return builder;
    }
}
