using System.Net;

namespace Platform.Gateway.IntegrationTests;

/// <summary>网关取不到宿主的签名公钥时：带令牌的请求返回 503，而不是 500 或放行。</summary>
public sealed class IssuerUnavailableTests(DownstreamStub downstream)
{
    [Fact]
    public async Task IssuerUnreachable_TokenRequest_Returns503()
    {
        using var gateway = new GatewayFactory(downstream, new Dictionary<string, string?>
        {
            // 端口 1 无人监听：模拟宿主不可达
            ["Gateway:Authentication:Issuer"] = "http://127.0.0.1:1/",
        });
        using var client = gateway.CreateClient(downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7()));
        var path = "/api/basedata/materials/" + Guid.CreateVersion7();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), GatewayFactory.Token);

        await GatewayFactory.ReadProblemAsync(response, HttpStatusCode.ServiceUnavailable, "common.dependency.unavailable");
        downstream.Find(path).ShouldBeNull();
    }
}
