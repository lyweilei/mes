using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using OpenIddict.Validation.AspNetCore;
using Platform.Identity.Accounts;
using Platform.Identity.Operators;
using Platform.Identity.Persistence;
using Platform.Identity.Sessions;
using Platform.Identity.Sms;
using Platform.Identity.Wechat;
using Platform.Kernel.Accounts;
using Platform.Kernel.Data;
using Platform.Kernel.Messaging;
using Platform.Kernel.MultiTenancy;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Platform.Identity;

/// <summary>登录与令牌的装配（BE-006，ADR 0008）。</summary>
public static class IdentityServiceCollectionExtensions
{
    /// <summary>
    /// 注册平台层账号表、验证码服务、短信发送器、OpenIddict 服务端（签发）与校验端（应用层自行校验令牌，方案 §3.2），
    /// 并把 OpenIddict 校验设为默认认证方案。须在 <c>AddKernelData</c> 之后调用。
    /// </summary>
    public static IServiceCollection AddPlatformIdentity(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var section = configuration.GetSection(PlatformIdentityOptions.SectionName);
        var settings = section.Get<PlatformIdentityOptions>() ?? new PlatformIdentityOptions();
        services.AddOptions<PlatformIdentityOptions>().Bind(section);

        services.AddSingleton(new SystemModelConfiguration(IdentityModel.Configure));
        services.TryAddScoped<TenantUserAccountStore>();
        services.TryAddScoped<ITenantUserAccountRegistry>(provider => provider.GetRequiredService<TenantUserAccountStore>());
        services.TryAddScoped<ITenantSessionRevoker>(provider => provider.GetRequiredService<TenantUserAccountStore>());
        services.TryAddScoped<SessionService>();
        services.AddHttpContextAccessor();
        services.TryAddScoped<OperatorAuditLogger>();
        services.TryAddScoped<IOperatorAuditLog>(provider => provider.GetRequiredService<OperatorAuditLogger>());
        services.TryAddScoped<OperatorAccountStore>();
        services.AddHostedService<OperatorSeedService>();
        services.TryAddScoped<SmsVerificationService>();
        services.TryAddScoped<PasswordService>();
        services.TryAddScoped<WechatLoginService>();
        services.AddHttpClient<IWechatOAuthClient, WechatOAuthClient>(client => client.Timeout = TimeSpan.FromSeconds(10));
        services.TryAddScoped<IAccountPhoneChanger, AccountPhoneChanger>();
        services.TryAddScoped<IAccountReverifier, AccountReverifier>();
        AddSmsSender(services, settings.Sms, environment);

        services.AddOpenIddict()
            .AddCore(core => core.UseEntityFrameworkCore().UseDbContext<SystemDbContext>().ReplaceDefaultEntities<Guid>())
            .AddServer(server =>
            {
                // 租户与运营后台是两个登录入口（PRD F-A08），共用同一个签发服务；各自的授权类型只在自己的入口处理
                server.SetTokenEndpointUris(IdentityEndpoints.TokenRoute.TrimStart('/'), OperatorEndpoints.TokenRoute.TrimStart('/'))
                    .SetRevocationEndpointUris(IdentityEndpoints.RevocationRoute.TrimStart('/'), OperatorEndpoints.RevocationRoute.TrimStart('/'));

                server.AllowCustomFlow(IdentityEndpoints.SmsCodeGrantType)
                    .AllowCustomFlow(IdentityEndpoints.PasswordGrantType)
                    .AllowCustomFlow(IdentityEndpoints.WechatCodeGrantType)
                    .AllowCustomFlow(IdentityEndpoints.WechatBindGrantType)
                    .AllowCustomFlow(OperatorEndpoints.SmsCodeGrantType)
                    .AllowCustomFlow(OperatorEndpoints.PasswordGrantType)
                    .AllowCustomFlow(OperatorEndpoints.WechatCodeGrantType)
                    .AllowCustomFlow(OperatorEndpoints.WechatBindGrantType)
                    .AllowRefreshTokenFlow();

                // 后台端与微信端都是公开客户端（浏览器 / 公众号网页），没有可保密的客户端密钥
                server.AcceptAnonymousClients();
                server.RegisterScopes(Scopes.OfflineAccess);

                // 访问令牌 15 分钟；刷新令牌固定 7 天且续期不延长 = 会话 7 天（PRD F-A05）
                server.SetAccessTokenLifetime(settings.AccessTokenLifetime)
                    .SetRefreshTokenLifetime(settings.SessionLifetime)
                    .DisableSlidingRefreshTokenExpiration();

                // 访问令牌为签名 JWT（不加密），网关（BE-005）可用公钥做认证前置
                server.DisableAccessTokenEncryption();

                if (settings.Issuer is { } issuer)
                {
                    server.SetIssuer(issuer);
                }

                AddCredentials(server, settings, environment);

                // 应用只接受网关转发的流量（方案 §3.2），TLS 在网关终止
                server.UseAspNetCore()
                    .EnableTokenEndpointPassthrough()
                    .DisableTransportSecurityRequirement();
            })
            .AddValidation(validation =>
            {
                validation.UseLocalServer();

                // 会话可被立即下线（BE-105）：校验访问令牌时核对其授权（会话）是否仍有效；刷新令牌的授权核对服务端默认就做
                validation.EnableAuthorizationEntryValidation();
                validation.UseAspNetCore();
            });

        services.AddAuthentication(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        services.AddAuthorization(authorization =>
        {
            // 运营后台：运营令牌带 ops_role（租户令牌没有）；超级管理员才能管理账号、看平台操作日志
            authorization.AddPolicy(OperatorPolicies.Operator, policy => policy.RequireAuthenticatedUser().RequireClaim(OperatorClaimTypes.Role));
            authorization.AddPolicy(
                OperatorPolicies.SuperAdmin,
                policy => policy.RequireAuthenticatedUser().RequireClaim(OperatorClaimTypes.Role, OperatorRoles.SuperAdmin));
        });
        return services;
    }

    private static void AddSmsSender(IServiceCollection services, SmsCodeOptions settings, IHostEnvironment environment)
    {
        if (!string.Equals(settings.Sender, SmsCodeOptions.LogSender, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"未知的短信发送器 Identity:Sms:Sender = {settings.Sender}。");
        }

        if (environment.IsProduction())
        {
            // 只写日志的发送器会把验证码写进日志：生产环境宁可起不来（ADR 0008）
            throw new InvalidOperationException("生产环境不能使用只写日志的短信发送器，请接入短信服务商并配置 Identity:Sms:Sender。");
        }

        services.TryAddSingleton<ISmsSender, LoggingSmsSender>();
    }

    private static void AddCredentials(OpenIddictServerBuilder server, PlatformIdentityOptions settings, IHostEnvironment environment)
    {
        if (settings.SigningCertificate.IsConfigured && settings.EncryptionCertificate.IsConfigured)
        {
            server.AddSigningCertificate(LoadCertificate(settings.SigningCertificate))
                .AddEncryptionCertificate(LoadCertificate(settings.EncryptionCertificate));
            return;
        }

        if (environment.IsProduction())
        {
            throw new InvalidOperationException("生产环境必须配置 Identity:SigningCertificate 与 Identity:EncryptionCertificate。");
        }

        // 开发、测试：临时密钥，重启后已签发的令牌全部失效
        server.AddEphemeralSigningKey().AddEphemeralEncryptionKey();
    }

    private static X509Certificate2 LoadCertificate(CertificateOptions certificate) =>
        X509CertificateLoader.LoadPkcs12FromFile(certificate.Path!, certificate.Password);
}
