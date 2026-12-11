using Microsoft.AspNetCore.Authorization;
using OpenIddict.Validation.AspNetCore;

namespace Platform.Gateway;

/// <summary>网关认证前置的配置（配置节 <c>Gateway:Authentication</c>）。</summary>
public sealed class GatewayAuthenticationOptions
{
    public const string SectionName = "Gateway:Authentication";

    /// <summary>
    /// 令牌签发方，必须与宿主签发的访问令牌的 <c>iss</c> 一致（宿主配置了 <c>Identity:Issuer</c> 时即为该值；未配置时为宿主被访问的地址）。
    /// 网关从 <c>{Issuer}.well-known/openid-configuration</c> 取签名公钥，因此该地址须能从网关访问。
    /// </summary>
    public Uri? Issuer { get; set; }
}

/// <summary>
/// 认证前置（方案 §3.2，ADR 0017）：网关用宿主公布的公钥校验访问令牌（OpenIddict 校验端），提前拒绝无效请求；
/// 宿主仍自行校验令牌，网关不向宿主传递任何身份信息。
/// </summary>
public static class GatewayAuthentication
{
    public static IServiceCollection AddGatewayAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(GatewayAuthenticationOptions.SectionName);
        var settings = section.Get<GatewayAuthenticationOptions>() ?? new GatewayAuthenticationOptions();
        if (settings.Issuer is not { IsAbsoluteUri: true } issuer)
        {
            // 失败即关闭：没有签发方就无法校验令牌，宁可起不来也不放行
            throw new InvalidOperationException($"网关必须配置 {GatewayAuthenticationOptions.SectionName}:Issuer（宿主令牌签发方的绝对地址）。");
        }

        services.AddOptions<GatewayAuthenticationOptions>().Bind(section);
        services.AddOpenIddict()
            .AddValidation(validation =>
            {
                validation.SetIssuer(issuer);
                validation.UseSystemNetHttp();
                // 默认会从表单正文里找 access_token：读表单会耗尽请求流，YARP 随后转发空正文，
                // 表单编码的令牌请求（POST /api/auth/token）因此到不了宿主。令牌只从 Authorization 头读取
                validation.UseAspNetCore()
                    .DisableAccessTokenExtractionFromBodyForm();
            });

        services.AddAuthentication(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        services.AddAuthorization(options =>
        {
            // 默认拒绝：没有显式标为匿名（YARP 路由 AuthorizationPolicy = anonymous，或端点 AllowAnonymous）的请求都必须带有效令牌，
            // 新增路由忘了配置时是「多拦」而不是「漏放」
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build();
        });
        return services;
    }
}
