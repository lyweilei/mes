using System.Net;

namespace Platform.Gateway.IntegrationTests;

/// <summary>剥离外部请求中的租户 / 身份 / 转发头（方案 §3.2）：下游看不到客户端伪造的值。</summary>
public sealed class HeaderStrippingTests(DownstreamStub downstream) : IDisposable
{
    private readonly GatewayFactory _gateway = new(downstream);

    private static CancellationToken Token => GatewayFactory.Token;

    public void Dispose() => _gateway.Dispose();

    [Fact]
    public async Task SpoofedIdentityAndForwardingHeaders_AreNotForwarded()
    {
        var path = "/api/basedata/materials/" + Guid.CreateVersion7();
        using var client = _gateway.CreateClient(downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7()));
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Add("X-Tenant-Id", Guid.CreateVersion7().ToString());
        request.Headers.Add("x-tenant", "other");
        request.Headers.Add("X-User-Id", Guid.CreateVersion7().ToString());
        request.Headers.Add("X-Mes-Tenant", "other");
        request.Headers.Add("X-Forwarded-For", "10.0.0.1");
        request.Headers.Add("X-Forwarded-Host", "evil.example");
        request.Headers.Add("Forwarded", "for=10.0.0.1");
        request.Headers.Add("X-Real-IP", "10.0.0.1");
        request.Headers.Add("X-Original-URL", "/ops-api/tenants");
        request.Headers.Add("X-Device-Id", "device-1");

        using var response = await client.SendAsync(request, Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var headers = downstream.Find(path).ShouldNotBeNull().Headers;
        headers.Keys.ShouldNotContain("X-Tenant-Id");
        headers.Keys.ShouldNotContain("X-Tenant");
        headers.Keys.ShouldNotContain("X-User-Id");
        headers.Keys.ShouldNotContain("X-Mes-Tenant");
        headers.Keys.ShouldNotContain("Forwarded");
        headers.Keys.ShouldNotContain("X-Real-IP");
        headers.Keys.ShouldNotContain("X-Original-URL");
        // 转发链路头由网关按真实连接重新生成
        headers["X-Forwarded-For"].ShouldBe(GatewayFactory.DefaultRemoteIp);
        headers["X-Forwarded-Host"].ShouldNotContain("evil.example");
        // 设备标识只用于限流（ADR 0008 #19），照常转发
        headers["X-Device-Id"].ShouldBe("device-1");
    }

    [Fact]
    public async Task SpoofedHeaders_OnAnonymousLoginEndpoint_AreNotForwarded()
    {
        using var client = _gateway.CreateClient(accessToken: null);
        var marker = Guid.CreateVersion7().ToString();
        var bodyMarker = Guid.CreateVersion7().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/auth/sms-codes", UriKind.Relative))
        {
            // 请求体带唯一标记，用来在共享的下游桩里找到本用例的请求（其他用例会并行请求同一路径）
            Content = new StringContent($"{{\"marker\":\"{bodyMarker}\"}}"),
        };
        request.Headers.Add("X-Tenant-Id", marker);
        request.Headers.Add("X-Forwarded-For", "10.0.0.1");

        using var response = await client.SendAsync(request, Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        downstream.Requests.ShouldNotContain(forwarded => forwarded.Headers.Values.Contains(marker));
        downstream.Requests.Single(forwarded => forwarded.Body.Contains(bodyMarker, StringComparison.Ordinal))
            .Headers["X-Forwarded-For"].ShouldBe(GatewayFactory.DefaultRemoteIp);
    }

    [Theory]
    [InlineData("X-Tenant-Id", true)]
    [InlineData("x-tenantid", true)]
    [InlineData("X-User-Id", true)]
    [InlineData("X-Forwarded-Proto", true)]
    [InlineData("forwarded", true)]
    [InlineData("X-MS-CLIENT-PRINCIPAL-NAME", true)]
    [InlineData("Authorization", false)]
    [InlineData("X-Device-Id", false)]
    [InlineData("Content-Type", false)]
    [InlineData("traceparent", false)]
    public void IsUntrusted_MatchesNamesAndPrefixesIgnoringCase(string header, bool expected)
    {
        UntrustedHeaderStrippingMiddleware.IsUntrusted(header).ShouldBe(expected);
    }
}
