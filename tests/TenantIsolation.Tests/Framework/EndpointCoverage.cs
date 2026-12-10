using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Kernel.MultiTenancy;

namespace TenantIsolation.Tests.Framework;

/// <summary>端点键：HTTP 方法 + 路由模板原文（<c>*</c> 表示不限方法）。</summary>
public sealed record EndpointKey(string Method, string RoutePattern)
{
    public override string ToString() => $"{Method} {RoutePattern}";
}

/// <summary>宿主中的一个端点及其豁免理由。</summary>
public sealed record EndpointInfo(EndpointKey Key, string? ExemptReason)
{
    public bool IsExempt => ExemptReason is not null;
}

/// <summary>比对宿主端点与跨租户用例：找出未覆盖的接口与指向不存在接口的用例。</summary>
public static class EndpointCoverage
{
    /// <summary>读取宿主中全部路由端点。</summary>
    public static IReadOnlyList<EndpointInfo> FromDataSource(EndpointDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        return [.. dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var pattern = endpoint.RoutePattern.RawText ?? throw new InvalidOperationException($"端点 {endpoint.DisplayName} 没有路由模板原文。");
                var normalized = pattern.StartsWith('/') ? pattern : "/" + pattern;
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } httpMethods ? httpMethods : ["*"];
                var exempt = endpoint.Metadata.GetMetadata<TenantIsolationExemptAttribute>()?.Reason;
                return methods.Select(method => new EndpointInfo(new EndpointKey(method.ToUpperInvariant(), normalized), exempt));
            })
            .Distinct()
            .OrderBy(info => info.Key.RoutePattern, StringComparer.Ordinal)
            .ThenBy(info => info.Key.Method, StringComparer.Ordinal)];
    }

    /// <summary>没有被任何用例覆盖、也没有豁免的端点。</summary>
    public static IReadOnlyList<EndpointKey> FindUncovered(IEnumerable<EndpointInfo> endpoints, IEnumerable<EndpointKey> covered)
    {
        var coveredSet = covered.ToHashSet();
        return [.. endpoints.Where(endpoint => !endpoint.IsExempt && !coveredSet.Contains(endpoint.Key)).Select(endpoint => endpoint.Key)];
    }

    /// <summary>指向宿主中不存在（或已豁免）的端点的用例：路由改名后用例没跟上，覆盖就是假的。</summary>
    public static IReadOnlyList<EndpointKey> FindStale(IEnumerable<EndpointInfo> endpoints, IEnumerable<EndpointKey> covered)
    {
        var testable = endpoints.Where(endpoint => !endpoint.IsExempt).Select(endpoint => endpoint.Key).ToHashSet();
        return [.. covered.Distinct().Where(key => !testable.Contains(key))];
    }
}
