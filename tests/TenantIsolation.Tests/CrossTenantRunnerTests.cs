using TenantIsolation.Tests.Framework;
using TenantIsolation.Tests.Hosting;
using TenantIsolation.Tests.Probe;

namespace TenantIsolation.Tests;

/// <summary>框架自检：执行器必须能发现真实的泄露，也不能被写错的用例糊弄过去。</summary>
public class CrossTenantRunnerTests(IsolationHostFixture fixture)
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_AgainstLeakyEndpoint_Fails()
    {
        // 反例接口用 SystemDbContext 绕过了租户隔离：其他租户能读到本租户的数据
        var leaky = CrossTenantCase.NotFound("GET", "/api/probe/leaky-items/{id:guid}", async (owner, cancellationToken) =>
        {
            var created = await owner.PostAsync<ProbeItemDto>("/api/probe/items", new ProbeItemRequest("leak-" + Guid.CreateVersion7()), cancellationToken);
            return new CrossTenantRequest($"/api/probe/leaky-items/{created.Id}", Marker: created.Name);
        });

        var exception = await RecordFailureAsync(leaky);

        exception.Message.ShouldContain("越权");
    }

    [Fact]
    public async Task Run_WhenOwnerRequestAlsoFails_ReportsInvalidCase()
    {
        // 用例写错（路径根本不存在）时，其他租户同样拿到 404，必须由正向对照揭穿，而不是误报通过
        var broken = CrossTenantCase.NotFound("GET", "/api/probe/items/{id:guid}", (_, _) =>
            Task.FromResult(new CrossTenantRequest($"/api/probe/items/{Guid.CreateVersion7()}")));

        var exception = await RecordFailureAsync(broken);

        exception.Message.ShouldContain("正向对照失败");
    }

    [Fact]
    public async Task Run_ListCaseWithMarkerMissingForOwner_ReportsInvalidCase()
    {
        var broken = CrossTenantCase.NotListed("GET", "/api/probe/items", (_, _) =>
            Task.FromResult(new CrossTenantRequest("/api/probe/items", Marker: "never-created-" + Guid.CreateVersion7())));

        var exception = await RecordFailureAsync(broken);

        exception.Message.ShouldContain("正向对照失败");
    }

    [Fact]
    public void Catalog_DiscoversSpecsInAssembly()
    {
        CrossTenantCatalog.Cases.Keys.ShouldContain("GET /api/probe/items/{id:guid}");
    }

    /// <summary>
    /// 执行用例并返回执行器给出的断言失败。Shouldly 的 Should.ThrowAsync 会把内层的 ShouldAssertException 原样抛出，
    /// 不能用来断言「断言会失败」，所以这里手工捕获。
    /// </summary>
    private async Task<ShouldAssertException> RecordFailureAsync(CrossTenantCase testCase)
    {
        try
        {
            await CrossTenantRunner.RunAsync(testCase, tenantId => fixture.CreateClient(tenantId), CancellationToken);
        }
        catch (ShouldAssertException exception)
        {
            return exception;
        }

        throw new InvalidOperationException($"执行器没有对用例 {testCase.Id} 报告失败。");
    }
}
