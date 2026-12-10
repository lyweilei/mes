using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Gateway.IntegrationTests;

/// <summary>
/// 真实网关（<c>Platform.Gateway</c> 的 <c>Program</c>）：转发目标与令牌签发方都指向 <see cref="DownstreamStub"/>。
/// <paramref name="settings"/> 覆盖配置（如限流配额）。
/// </summary>
public sealed class GatewayFactory(DownstreamStub downstream, IReadOnlyDictionary<string, string?>? settings = null) : WebApplicationFactory<Program>
{
    /// <summary>
    /// 测试用的来源 IP 请求头：TestServer 没有真实连接，由它设置 <c>Connection.RemoteIpAddress</c>（在网关管道之前生效）。
    /// </summary>
    public const string RemoteIpHeader = "Test-Remote-Ip";

    public const string DefaultRemoteIp = "203.0.113.10";

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>带访问令牌的客户端。</summary>
    public HttpClient CreateClient(string? accessToken, string remoteIp = DefaultRemoteIp)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(RemoteIpHeader, remoteIp);
        if (accessToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return client;
    }

    public static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement.Clone();
        body.GetProperty("code").GetString().ShouldBe(code);
        body.GetProperty("messageKey").GetString().ShouldBe("error." + code);
        return body;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Gateway:Authentication:Issuer", downstream.BaseAddress.AbsoluteUri);
        builder.UseSetting("ReverseProxy:Clusters:host:Destinations:host:Address", downstream.BaseAddress.AbsoluteUri);
        builder.UseSetting("Otlp:Endpoint", string.Empty);
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, RemoteIpStartupFilter>());
    }

    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[RemoteIpHeader], out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
