using TenantIsolation.Tests.Framework;

namespace TenantIsolation.Tests;

/// <summary>覆盖率比对逻辑的单元测试（不依赖宿主）。</summary>
public class EndpointCoverageTests
{
    private static readonly EndpointKey _getItem = new("GET", "/api/basedata/materials/{id:guid}");
    private static readonly EndpointKey _deleteItem = new("DELETE", "/api/basedata/materials/{id:guid}");
    private static readonly EndpointKey _health = new("*", "/health");

    private static readonly EndpointInfo[] _endpoints =
    [
        new(_getItem, null),
        new(_deleteItem, null),
        new(_health, "健康检查"),
    ];

    [Fact]
    public void FindUncovered_ReportsEndpointsWithoutCase()
    {
        EndpointCoverage.FindUncovered(_endpoints, [_getItem]).ShouldBe([_deleteItem]);
    }

    [Fact]
    public void FindUncovered_IgnoresExemptEndpoints()
    {
        EndpointCoverage.FindUncovered(_endpoints, [_getItem, _deleteItem]).ShouldBeEmpty();
    }

    [Fact]
    public void FindUncovered_DistinguishesHttpMethods()
    {
        // 同一路由的 GET 有用例不代表 DELETE 也覆盖了
        EndpointCoverage.FindUncovered(_endpoints, [_getItem]).ShouldContain(_deleteItem);
    }

    [Fact]
    public void FindStale_ReportsCaseForMissingOrExemptEndpoint()
    {
        var renamed = new EndpointKey("GET", "/api/basedata/material/{id:guid}");

        EndpointCoverage.FindStale(_endpoints, [_getItem, renamed, _health]).ShouldBe([renamed, _health]);
    }
}
