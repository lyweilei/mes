using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Kernel.Web;

/// <summary>
/// 受信任的网关地址（配置节 <c>ForwardedHeaders</c>）。默认只信任本机回环地址（本地开发网关与宿主同机）；
/// 部署时把网关所在的地址或网段加进来。
/// </summary>
public sealed class GatewayForwardedHeadersOptions
{
    public const string SectionName = "ForwardedHeaders";

    /// <summary>网关的 IP 地址，如 <c>10.0.3.17</c>。</summary>
    public IList<string> KnownProxies { get; } = [];

    /// <summary>网关所在网段（CIDR），如 <c>10.0.0.0/16</c>。</summary>
    public IList<string> KnownNetworks { get; } = [];
}

/// <summary>
/// 宿主信任网关转发的客户端 IP（ADR 0008 #19、ADR 0017）：只处理 <c>X-Forwarded-For</c>、只取最后一跳，且只在连接来自受信网关时生效。
/// 网关已剥离外部带来的 <c>X-Forwarded-*</c> 并按真实连接重新生成，因此宿主拿到的是客户端的真实 IP（验证码按 IP 限流依赖它）。
/// 不处理 <c>X-Forwarded-Host</c> / <c>Proto</c>：令牌签发方（<c>iss</c>）由宿主被访问的地址决定，不能随外部请求变化。
/// </summary>
public static class GatewayForwardedHeaders
{
    public static IServiceCollection AddGatewayForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var settings = new GatewayForwardedHeadersOptions();
        configuration.GetSection(GatewayForwardedHeadersOptions.SectionName).Bind(settings);
        var proxies = settings.KnownProxies.Select(IPAddress.Parse).ToList();
        var networks = settings.KnownNetworks.Select(network => System.Net.IPNetwork.Parse(network)).ToList();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            options.ForwardLimit = 1;
            foreach (var proxy in proxies)
            {
                options.KnownProxies.Add(proxy);
            }

            foreach (var network in networks)
            {
                options.KnownIPNetworks.Add(network);
            }
        });
        return services;
    }

    /// <summary>放在管道最前（请求日志之前），之后的环节看到的 <c>RemoteIpAddress</c> 都是客户端 IP。</summary>
    public static IApplicationBuilder UseGatewayForwardedHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseForwardedHeaders();
    }
}
