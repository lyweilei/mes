using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Platform.Kernel.Web.UnitTests;

/// <summary>宿主只在连接来自受信网关时采用 X-Forwarded-For（ADR 0008 #19、ADR 0017）。</summary>
public class GatewayForwardedHeadersTests
{
    private const string ConnectionIpHeader = "Test-Connection-Ip";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("127.0.0.1", "198.51.100.7", "198.51.100.7")]
    [InlineData("127.0.0.1", "10.9.9.9, 198.51.100.7", "198.51.100.7")]
    [InlineData("203.0.113.5", "198.51.100.7", "203.0.113.5")]
    [InlineData("10.20.0.4", "198.51.100.7", "198.51.100.7")]
    [InlineData("172.16.0.9", "198.51.100.7", "198.51.100.7")]
    public async Task ClientIp_IsTakenFromForwardedFor_OnlyFromTrustedGateway(string connectionIp, string forwardedFor, string expected)
    {
        await using var app = await StartAsync(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:KnownNetworks:0"] = "10.20.0.0/16",
            ["ForwardedHeaders:KnownProxies:0"] = "172.16.0.9",
        });
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/ip", UriKind.Relative));
        request.Headers.Add(ConnectionIpHeader, connectionIp);
        request.Headers.Add("X-Forwarded-For", forwardedFor);

        using var response = await client.SendAsync(request, Token);

        (await response.Content.ReadAsStringAsync(Token)).ShouldBe(expected);
    }

    private static async Task<WebApplication> StartAsync(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddGatewayForwardedHeaders(builder.Configuration);

        var app = builder.Build();
        // TestServer 没有真实连接：先按测试头设置连接地址，再交给转发头中间件
        app.Use((context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(context.Request.Headers[ConnectionIpHeader].ToString());
            return next(context);
        });
        app.UseGatewayForwardedHeaders();
        app.MapGet("/ip", (HttpContext context) => context.Connection.RemoteIpAddress?.ToString());

        await app.StartAsync(Token);
        return app;
    }
}
