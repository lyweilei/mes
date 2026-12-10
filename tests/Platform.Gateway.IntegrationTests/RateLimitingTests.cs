using System.Globalization;
using System.Net;

namespace Platform.Gateway.IntegrationTests;

/// <summary>按租户 / 用户限流，未登录按来源 IP；超限 429 + <c>common.request.rate_limited</c> + <c>Retry-After</c>。</summary>
public sealed class RateLimitingTests(DownstreamStub downstream)
{
    private static CancellationToken Token => GatewayFactory.Token;

    private GatewayFactory CreateGateway(int perTenant = 1000, int perUser = 1000, int perClientIp = 1000) => new(downstream, new Dictionary<string, string?>
    {
        ["Gateway:RateLimiting:PerTenant:PermitLimit"] = perTenant.ToString(CultureInfo.InvariantCulture),
        ["Gateway:RateLimiting:PerUser:PermitLimit"] = perUser.ToString(CultureInfo.InvariantCulture),
        ["Gateway:RateLimiting:PerClientIp:PermitLimit"] = perClientIp.ToString(CultureInfo.InvariantCulture),
        ["Gateway:RateLimiting:PerTenant:Window"] = "01:00:00",
        ["Gateway:RateLimiting:PerUser:Window"] = "01:00:00",
        ["Gateway:RateLimiting:PerClientIp:Window"] = "01:00:00",
    });

    [Fact]
    public async Task PerUser_ExceedingQuota_Returns429WithRetryAfterAndIsNotForwarded()
    {
        using var gateway = CreateGateway(perUser: 2);
        var tenantId = Guid.CreateVersion7();
        using var user = gateway.CreateClient(downstream.IssueAccessToken(tenantId, Guid.CreateVersion7()));
        using var colleague = gateway.CreateClient(downstream.IssueAccessToken(tenantId, Guid.CreateVersion7()));

        (await GetAsync(user)).ShouldBe(HttpStatusCode.OK);
        (await GetAsync(user)).ShouldBe(HttpStatusCode.OK);
        var path = "/api/basedata/materials/" + Guid.CreateVersion7();
        using var rejected = await user.GetAsync(new Uri(path, UriKind.Relative), Token);

        await GatewayFactory.ReadProblemAsync(rejected, HttpStatusCode.TooManyRequests, "common.request.rate_limited");
        int.Parse(rejected.Headers.GetValues("Retry-After").ShouldHaveSingleItem(), CultureInfo.InvariantCulture).ShouldBeGreaterThan(0);
        downstream.Find(path).ShouldBeNull();
        // 同租户的其他用户不受影响
        (await GetAsync(colleague)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PerTenant_QuotaIsSharedByUsersOfTheTenantOnly()
    {
        using var gateway = CreateGateway(perTenant: 3);
        var tenantId = Guid.CreateVersion7();
        using var first = gateway.CreateClient(downstream.IssueAccessToken(tenantId, Guid.CreateVersion7()));
        using var second = gateway.CreateClient(downstream.IssueAccessToken(tenantId, Guid.CreateVersion7()));
        using var otherTenant = gateway.CreateClient(downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7()));

        (await GetAsync(first)).ShouldBe(HttpStatusCode.OK);
        (await GetAsync(second)).ShouldBe(HttpStatusCode.OK);
        (await GetAsync(first)).ShouldBe(HttpStatusCode.OK);
        (await GetAsync(second)).ShouldBe(HttpStatusCode.TooManyRequests);
        (await GetAsync(otherTenant)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Anonymous_IsLimitedPerClientIp_AndSpoofedForwardedForDoesNotEscape()
    {
        using var gateway = CreateGateway(perClientIp: 2);
        using var client = gateway.CreateClient(accessToken: null, remoteIp: "198.51.100.1");
        using var otherIp = gateway.CreateClient(accessToken: null, remoteIp: "198.51.100.2");

        (await PostLoginAsync(client)).ShouldBe(HttpStatusCode.OK);
        (await PostLoginAsync(client, spoofedForwardedFor: "10.0.0.1")).ShouldBe(HttpStatusCode.OK);
        using var rejected = await client.PostAsync(new Uri("/api/auth/sms-codes", UriKind.Relative), new StringContent("{}"), Token);
        await GatewayFactory.ReadProblemAsync(rejected, HttpStatusCode.TooManyRequests, "common.request.rate_limited");
        (await PostLoginAsync(client, spoofedForwardedFor: "10.0.0.2")).ShouldBe(HttpStatusCode.TooManyRequests);

        (await PostLoginAsync(otherIp)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task InvalidToken_IsCountedAgainstClientIp()
    {
        // 无效令牌的请求在授权之前就计数（按 IP），挡住用伪造令牌刷接口
        using var gateway = CreateGateway(perClientIp: 1);
        using var client = gateway.CreateClient("not-a-jwt", remoteIp: "198.51.100.3");

        (await GetAsync(client)).ShouldBe(HttpStatusCode.Unauthorized);
        (await GetAsync(client)).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Health_IsNotRateLimited()
    {
        using var gateway = CreateGateway(perClientIp: 1);
        using var client = gateway.CreateClient(accessToken: null);

        for (var i = 0; i < 3; i++)
        {
            using var response = await client.GetAsync(new Uri("/health", UriKind.Relative), Token);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Disabled_DoesNotLimit()
    {
        using var gateway = new GatewayFactory(downstream, new Dictionary<string, string?>
        {
            ["Gateway:RateLimiting:Enabled"] = "false",
            ["Gateway:RateLimiting:PerUser:PermitLimit"] = "1",
        });
        using var client = gateway.CreateClient(downstream.IssueAccessToken(Guid.CreateVersion7(), Guid.CreateVersion7()));

        (await GetAsync(client)).ShouldBe(HttpStatusCode.OK);
        (await GetAsync(client)).ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<HttpStatusCode> GetAsync(HttpClient client)
    {
        using var response = await client.GetAsync(new Uri("/api/basedata/materials/" + Guid.CreateVersion7(), UriKind.Relative), Token);
        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> PostLoginAsync(HttpClient client, string? spoofedForwardedFor = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/auth/sms-codes", UriKind.Relative)) { Content = new StringContent("{}") };
        if (spoofedForwardedFor is not null)
        {
            request.Headers.Add("X-Forwarded-For", spoofedForwardedFor);
        }

        using var response = await client.SendAsync(request, Token);
        return response.StatusCode;
    }
}
