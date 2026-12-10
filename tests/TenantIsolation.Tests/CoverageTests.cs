using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>
/// 新增接口未覆盖则 CI 失败（方案 §12.2、docs/standards/01 §5 T10）：宿主中的每个端点都要么有跨租户用例，
/// 要么标注 <c>ExemptFromTenantIsolation</c> 并写明理由。
/// </summary>
public class CoverageTests(IsolationHostFixture fixture)
{
    private IReadOnlyList<EndpointInfo> Endpoints => EndpointCoverage.FromDataSource(fixture.Services.GetRequiredService<EndpointDataSource>());

    private static IEnumerable<EndpointKey> Covered => CrossTenantCatalog.Cases.Values.Select(testCase => testCase.Endpoint);

    [Fact]
    public void EveryEndpoint_IsCoveredByCrossTenantCaseOrExempt()
    {
        var uncovered = EndpointCoverage.FindUncovered(Endpoints, Covered);

        uncovered.ShouldBeEmpty(
            "以下接口没有跨租户回归用例：请在 tests/TenantIsolation.Tests/Specs/<模块>/ 下继承 TenantIsolationSpec 补上；"
            + "确实不访问租户数据的接口用 ExemptFromTenantIsolation(\"理由\") 标注。"
            + Environment.NewLine + string.Join(Environment.NewLine, uncovered));
    }

    [Fact]
    public void EveryCase_TargetsAnExistingEndpoint()
    {
        var stale = EndpointCoverage.FindStale(Endpoints, Covered);

        stale.ShouldBeEmpty(
            "以下用例指向的接口不存在或已豁免（路由改名后用例没跟上？）："
            + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    [Fact]
    public void Host_ExposesEndpointsForCoverage()
    {
        // 防止覆盖率检查因为读不到端点而形同虚设
        Endpoints.ShouldContain(endpoint => endpoint.Key.RoutePattern == "/health" && endpoint.IsExempt);
        Endpoints.ShouldContain(endpoint => !endpoint.IsExempt);
    }
}
