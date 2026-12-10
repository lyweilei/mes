namespace TenantIsolation.Tests.Framework;

/// <summary>跨租户用例的判定方式。</summary>
public enum CrossTenantExpectation
{
    /// <summary>按 ID 访问单个资源（查询、修改、删除、状态动作）：其他租户得到 404（docs/standards/04 §4），本租户成功。</summary>
    NotFound,

    /// <summary>列表 / 查询类接口：其他租户请求成功但响应中不出现资源标记，本租户的响应中出现。</summary>
    NotListed,

    /// <summary>以上两种都不适用时（如新建接口），由用例自行断言。</summary>
    Custom,
}

/// <summary>攻击请求：其他租户与本租户各发一次，比较结果。</summary>
/// <param name="Path">实际请求路径，如 <c>/api/basedata/materials/0193...</c>。</param>
/// <param name="Body">JSON 请求体；没有时为 <see langword="null"/>。每次发送都重新序列化。</param>
/// <param name="Marker">只属于本租户资源的唯一文本（通常是 ID 或随机名称），不得出现在其他租户的响应中。</param>
public sealed record CrossTenantRequest(string Path, object? Body = null, string? Marker = null);

/// <summary>
/// 一个接口的跨租户回归用例。<see cref="Method"/> 与 <see cref="RoutePattern"/> 必须与宿主中的端点逐字一致
/// （如 <c>GET</c> + <c>/api/basedata/materials/{id:guid}</c>），覆盖率检查据此判断接口是否已覆盖。
/// </summary>
public sealed class CrossTenantCase
{
    private CrossTenantCase(
        string method,
        string routePattern,
        CrossTenantExpectation expectation,
        Func<TenantClient, CancellationToken, Task<CrossTenantRequest>>? arrange,
        Func<TenantClient, TenantClient, CancellationToken, Task>? verify,
        string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(routePattern);

        Method = method.ToUpperInvariant();
        RoutePattern = routePattern;
        Expectation = expectation;
        Arrange = arrange;
        Verify = verify;
        Description = description;
    }

    public string Method { get; }

    public string RoutePattern { get; }

    public CrossTenantExpectation Expectation { get; }

    /// <summary>以本租户身份准备资源，返回要发送的请求。</summary>
    public Func<TenantClient, CancellationToken, Task<CrossTenantRequest>>? Arrange { get; }

    /// <summary><see cref="CrossTenantExpectation.Custom"/> 的断言：参数依次为本租户、其他租户。</summary>
    public Func<TenantClient, TenantClient, CancellationToken, Task>? Verify { get; }

    /// <summary>同一接口有多个用例时用来区分。</summary>
    public string? Description { get; }

    /// <summary>端点键，与覆盖率检查一致。</summary>
    public EndpointKey Endpoint => new(Method, RoutePattern);

    /// <summary>用例唯一标识，也是测试结果中显示的名称。</summary>
    public string Id => Description is null ? Endpoint.ToString() : $"{Endpoint}（{Description}）";

    /// <summary>按 ID 访问单个资源：其他租户必须得到 404。</summary>
    public static CrossTenantCase NotFound(
        string method, string routePattern, Func<TenantClient, CancellationToken, Task<CrossTenantRequest>> arrange, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(arrange);
        return new(method, routePattern, CrossTenantExpectation.NotFound, arrange, null, description);
    }

    /// <summary>列表 / 查询：其他租户的响应中不得出现 <see cref="CrossTenantRequest.Marker"/>。</summary>
    public static CrossTenantCase NotListed(
        string method, string routePattern, Func<TenantClient, CancellationToken, Task<CrossTenantRequest>> arrange, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(arrange);
        return new(method, routePattern, CrossTenantExpectation.NotListed, arrange, null, description);
    }

    /// <summary>自定义断言（如新建接口：本租户新建的资源，其他租户看不到）。</summary>
    public static CrossTenantCase Custom(
        string method, string routePattern, Func<TenantClient, TenantClient, CancellationToken, Task> verify, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(verify);
        return new(method, routePattern, CrossTenantExpectation.Custom, null, verify, description);
    }

    public override string ToString() => Id;
}
