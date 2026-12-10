using System.Net;

namespace TenantIsolation.Tests.Framework;

/// <summary>
/// 执行一个跨租户用例：两个全新的租户，本租户准备资源；先以其他租户发起同样的请求（必须拿不到），
/// 再以本租户发起（必须成功）。后一步是正向对照：保证 404 / 不出现不是因为请求本身写错了。
/// </summary>
public static class CrossTenantRunner
{
    public static async Task RunAsync(CrossTenantCase testCase, Func<Guid, TenantClient> createClient, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentNullException.ThrowIfNull(createClient);

        using var owner = createClient(Guid.CreateVersion7());
        using var other = createClient(Guid.CreateVersion7());

        if (testCase.Expectation == CrossTenantExpectation.Custom)
        {
            await testCase.Verify!(owner, other, cancellationToken); // Custom 用例由工厂方法保证 Verify 不为空
            return;
        }

        var request = await testCase.Arrange!(owner, cancellationToken); // 非 Custom 用例由工厂方法保证 Arrange 不为空
        var method = new HttpMethod(testCase.Method);

        using (var response = await other.SendAsync(method, request.Path, request.Body, cancellationToken))
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            switch (testCase.Expectation)
            {
                case CrossTenantExpectation.NotFound:
                    response.StatusCode.ShouldBe(
                        HttpStatusCode.NotFound,
                        $"越权：{testCase.Id} 被其他租户以 {request.Path} 访问时应返回 404（docs/standards/04 §4），实际 {(int)response.StatusCode}：{body}");
                    break;

                case CrossTenantExpectation.NotListed:
                    response.IsSuccessStatusCode.ShouldBeTrue($"{testCase.Id} 以其他租户请求时应成功（返回空结果），实际 {(int)response.StatusCode}：{body}");
                    break;
            }

            if (request.Marker is not null)
            {
                body.ShouldNotContain(request.Marker, Case.Sensitive, $"越权：{testCase.Id} 向其他租户泄露了本租户的数据（{request.Marker}）");
            }
        }

        using (var response = await owner.SendAsync(method, request.Path, request.Body, cancellationToken))
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            response.IsSuccessStatusCode.ShouldBeTrue(
                $"正向对照失败：{testCase.Id} 以资源所属租户请求 {request.Path} 也没有成功（{(int)response.StatusCode}：{body}），用例本身有误，跨租户结论无效");

            if (testCase.Expectation == CrossTenantExpectation.NotListed)
            {
                request.Marker.ShouldNotBeNull($"{testCase.Id}：列表用例必须提供 Marker");
                body.ShouldContain(request.Marker, Case.Sensitive, $"正向对照失败：{testCase.Id} 的本租户响应中没有出现 {request.Marker}，用例本身有误");
            }
        }
    }
}
