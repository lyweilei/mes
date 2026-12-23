using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Gateway.IntegrationTests;

/// <summary>认证前置（方案 §3.2）：受保护路由拒绝无令牌 / 无效令牌，且不转发；登录接口与健康检查匿名可达。</summary>
public sealed class AuthenticationTests(DownstreamStub downstream) : IDisposable
{
    private readonly GatewayFactory _gateway = new(downstream);

    private static CancellationToken Token => GatewayFactory.Token;

    public void Dispose() => _gateway.Dispose();

    [Theory]
    [InlineData("/api/basedata/materials/")]
    [InlineData("/ops-api/tenants/")]
    [InlineData("/api/auth/sessions/")]
    public async Task ProtectedRoute_WithoutToken_Returns401AndIsNotForwarded(string prefix)
    {
        var path = prefix + Guid.CreateVersion7();
        using var client = _gateway.CreateClient(accessToken: null);

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);

        await GatewayFactory.ReadProblemAsync(response, HttpStatusCode.Unauthorized, "auth.session.expired");
        downstream.Find(path).ShouldBeNull();
    }

    public static TheoryData<string> InvalidTokens => ["garbage", "expired", "wrong-issuer", "wrong-key", "unsigned"];

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task ProtectedRoute_WithInvalidToken_Returns401AndIsNotForwarded(string kind)
    {
        var path = "/api/basedata/materials/" + Guid.CreateVersion7();
        using var otherKey = RSA.Create(2048);
        var token = kind switch
        {
            "garbage" => "not-a-jwt",
            "expired" => downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7(), lifetime: TimeSpan.FromMinutes(-10)),
            "wrong-issuer" => downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7(), issuer: "http://evil.example/"),
            "wrong-key" => downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7(), signingKey: new RsaSecurityKey(otherKey) { KeyId = downstream.SigningKey.KeyId }),
            _ => Unsigned(downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7())),
        };
        using var client = _gateway.CreateClient(token);

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);

        await GatewayFactory.ReadProblemAsync(response, HttpStatusCode.Unauthorized, "auth.session.expired");
        downstream.Find(path).ShouldBeNull();
    }

    [Fact]
    public async Task ProtectedRoute_WithValidToken_IsForwardedWithAuthorizationHeader()
    {
        // 宿主自行校验令牌（方案 §3.2）：网关原样转发 Authorization，不附加任何身份头
        var path = "/api/basedata/materials/" + Guid.CreateVersion7();
        var token = downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7());
        using var client = _gateway.CreateClient(token);

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var forwarded = downstream.Find(path).ShouldNotBeNull();
        forwarded.Headers["Authorization"].ShouldBe("Bearer " + token);
        forwarded.Headers.Keys.ShouldNotContain(name => name.StartsWith("X-Tenant", StringComparison.OrdinalIgnoreCase) || name.StartsWith("X-User", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("/api/auth/sms-codes")]
    [InlineData("/api/auth/token")]
    [InlineData("/api/auth/revoke")]
    public async Task LoginEndpoints_AreAnonymous(string path)
    {
        using var client = _gateway.CreateClient(accessToken: null);
        var before = downstream.Requests.Count(request => request.Path == path);

        using var response = await client.PostAsync(new Uri(path, UriKind.Relative), new StringContent("{}"), Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        downstream.Requests.Count(request => request.Path == path).ShouldBe(before + 1);
    }

    [Theory]
    [InlineData("POST", "/api/auth/password/reset")]
    [InlineData("GET", "/api/auth/wechat/authorize")]
    [InlineData("POST", "/ops-api/auth/password/reset")]
    [InlineData("GET", "/ops-api/auth/wechat/authorize")]
    public async Task PasswordResetAndWechatAuthorize_AreAnonymous(string method, string path)
    {
        using var client = _gateway.CreateClient(accessToken: null);
        var before = downstream.Requests.Count(request => request.Path == path);
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = method == "POST" ? new StringContent("{}") : null };

        using var response = await client.SendAsync(request, Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        downstream.Requests.Count(request => request.Path == path).ShouldBe(before + 1);
    }

    [Fact]
    public async Task TokenRequest_FormBody_IsForwardedIntact()
    {
        // 令牌请求是 form 请求体：网关的令牌校验不得读取它，否则转发出去的是空体
        using var client = _gateway.CreateClient(accessToken: null);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "sms_code",
            ["phone"] = "13800138000",
            ["code"] = "123456",
        });
        var expected = await content.ReadAsStringAsync(Token);

        using var response = await client.PostAsync(new Uri("/api/auth/token", UriKind.Relative), content, Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        downstream.Find("/api/auth/token")!.Body.ShouldBe(expected);
    }

    [Fact]
    public async Task ProtectedRoute_WithFormBody_IsForwardedIntact()
    {
        var path = "/api/basedata/materials/" + Guid.CreateVersion7();
        using var client = _gateway.CreateClient(downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7()));
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["name"] = "value" });

        using var response = await client.PostAsync(new Uri(path, UriKind.Relative), form, Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        downstream.Find(path).ShouldNotBeNull().Body.ShouldBe("name=value");
    }

    [Fact]
    public async Task ProtectedRoute_WithAccessTokenOnlyInFormBody_Returns401()
    {
        // 不从 form 请求体读取令牌（见 GatewayAuthentication）
        var path = "/api/basedata/materials/" + Guid.CreateVersion7();
        var token = downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7());
        using var client = _gateway.CreateClient(accessToken: null);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["access_token"] = token });

        using var response = await client.PostAsync(new Uri(path, UriKind.Relative), form, Token);

        await GatewayFactory.ReadProblemAsync(response, HttpStatusCode.Unauthorized, "auth.session.expired");
        downstream.Find(path).ShouldBeNull();
    }

    [Fact]
    public async Task LoginEndpoint_WithOtherMethod_IsNotAnonymous()
    {
        // 匿名名单精确到方法 + 路径
        using var client = _gateway.CreateClient(accessToken: null);

        using var response = await client.GetAsync(new Uri("/api/auth/token", UriKind.Relative), Token);

        await GatewayFactory.ReadProblemAsync(response, HttpStatusCode.Unauthorized, "auth.session.expired");
    }

    [Fact]
    public async Task UnroutedPath_WithoutToken_Returns401()
    {
        // 回退策略对未匹配路由的请求同样生效：对未登录者不暴露路由是否存在
        using var client = _gateway.CreateClient(accessToken: null);

        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), Token);

        await GatewayFactory.ReadProblemAsync(response, HttpStatusCode.Unauthorized, "auth.session.expired");
    }

    [Fact]
    public async Task Health_IsAnonymous()
    {
        using var client = _gateway.CreateClient(accessToken: null);

        using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void MissingIssuer_FailsAtStartup()
    {
        var configuration = new ConfigurationBuilder().Build();

        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddGatewayAuthentication(configuration));
    }

    private static string Unsigned(string jwt)
    {
        // alg=none：去掉签名段并改写头
        var parts = jwt.Split('.');
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"at+jwt"}""");
        return $"{header}.{parts[1]}.";
    }
}
