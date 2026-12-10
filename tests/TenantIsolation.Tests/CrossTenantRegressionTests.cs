using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Hosting;

namespace TenantIsolation.Tests;

/// <summary>执行 <c>Specs/</c> 下声明的全部跨租户用例（QA-001）：每个接口「换个租户访问必须拿不到」。</summary>
public class CrossTenantRegressionTests(IsolationHostFixture fixture)
{
    public static TheoryData<string> CaseIds => CrossTenantCatalog.CaseIds();

    [Theory]
    [MemberData(nameof(CaseIds))]
    public Task Endpoint_AccessedByAnotherTenant_RevealsNothing(string caseId) =>
        CrossTenantRunner.RunAsync(CrossTenantCatalog.Cases[caseId], tenantId => fixture.CreateClient(tenantId), TestContext.Current.CancellationToken);
}
