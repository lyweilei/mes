using System.Security.Claims;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Platform.Identity.Accounts;
using Platform.Identity.Sms;
using Platform.Kernel.Auditing;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Platform.Identity;

/// <summary>当前登录用户（顶部用户信息）。姓名等资料在基础资料【用户】（BE-102）就绪后补充。</summary>
/// <param name="UserId">用户 ID（令牌的 <c>sub</c>）。</param>
/// <param name="TenantId">所属租户。</param>
/// <param name="Phone">登录手机号。</param>
public sealed record CurrentUser(Guid UserId, Guid TenantId, string Phone);

/// <summary>获取验证码的请求体。</summary>
/// <param name="Phone">11 位手机号。</param>
public sealed record SendSmsCodeRequest(string? Phone);

/// <summary>
/// 登录接口（PRD F-A01、F-A05）：
/// <list type="bullet">
/// <item><c>POST /api/auth/sms-codes</c> 获取验证码（JSON）。</item>
/// <item><c>POST /api/auth/token</c> OAuth 2.0 令牌端点（表单）：<c>grant_type=sms_code</c> 用手机号 + 验证码登录；<c>grant_type=refresh_token</c> 续期。</item>
/// <item><c>POST /api/auth/revoke</c> 吊销刷新令牌（退出登录），由 OpenIddict 直接处理。</item>
/// <item><c>GET /api/auth/me</c> 当前登录用户（需要令牌）。</item>
/// </list>
/// </summary>
public static class IdentityEndpoints
{
    public const string RoutePrefix = "/api/auth";
    public const string SmsCodesRoute = RoutePrefix + "/sms-codes";
    public const string TokenRoute = RoutePrefix + "/token";
    public const string RevocationRoute = RoutePrefix + "/revoke";
    public const string CurrentUserRoute = RoutePrefix + "/me";

    /// <summary>短信验证码登录的授权类型（OAuth 2.0 扩展授权，RFC 6749 §4.5）。</summary>
    public const string SmsCodeGrantType = "sms_code";

    /// <summary>设备标识请求头，只用于设备维度的发送限流。</summary>
    public const string DeviceIdHeader = "X-Device-Id";

    private const string PhoneParameter = "phone";
    private const string CodeParameter = "code";
    private const int MaxDeviceIdLength = 64;

    /// <summary>映射登录接口。登录接口运行在租户上下文建立之前，不访问租户数据。</summary>
    public static IEndpointConventionBuilder MapPlatformIdentity(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(RoutePrefix)
            .AllowAnonymous()
            .WithTags("auth")
            .ExemptFromTenantIsolation("登录链路运行在租户上下文建立之前，只读写平台层账号与验证码（方案 §3.6）");

        group.MapPost("/sms-codes", SendSmsCodeAsync)
            .WithName("SendSmsCode")
            .WithSummary("获取登录验证码")
            .Produces<SmsCodeSent>()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapPost("/token", IssueTokenAsync)
            .WithName("IssueToken")
            .WithSummary("验证码登录或刷新令牌（OAuth 2.0 令牌端点，application/x-www-form-urlencoded）")
            .ExcludeFromDescription();

        // 需要令牌，不能放进上面的匿名路由组（AllowAnonymous 会覆盖 RequireAuthorization）
        endpoints.MapGet(CurrentUserRoute, GetCurrentUserAsync)
            .RequireAuthorization()
            .WithTags("auth")
            .WithName("GetCurrentUser")
            .WithSummary("当前登录用户")
            .Produces<CurrentUser>()
            .ExemptFromTenantIsolation("只按令牌中的用户读取其平台层账号，不接受任何资源标识，不访问租户数据");

        return group;
    }

    private static async Task<IResult> GetCurrentUserAsync(
        ITenantContext tenant,
        TenantUserAccountStore accounts,
        CancellationToken cancellationToken)
    {
        if (tenant is not { TenantId: { } tenantId, UserId: { } userId })
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        // 账号已停用（或被移到其他租户）：与续期一致按会话失效处理（PRD F-A05）
        var account = await accounts.FindActiveByUserIdAsync(userId, cancellationToken).ConfigureAwait(false);
        return account is null || account.TenantId != tenantId
            ? new AppError(AuthErrors.SessionExpired).ToHttpResult()
            : Results.Ok(new CurrentUser(account.UserId, account.TenantId, account.Phone));
    }

    private static async Task<IResult> SendSmsCodeAsync(
        SendSmsCodeRequest? request,
        HttpContext httpContext,
        SmsVerificationService verifications,
        CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(request?.Phone) is not { } phone)
        {
            return AppError.Validation(FieldError.Validation(PhoneParameter, string.IsNullOrWhiteSpace(request?.Phone) ? "validation.required" : "validation.pattern"))
                .ToHttpResult();
        }

        var source = new SmsCodeRequest(phone, httpContext.Connection.RemoteIpAddress?.ToString(), ReadDeviceId(httpContext));
        var result = await verifications.SendAsync(source, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> IssueTokenAsync(
        HttpContext httpContext,
        SmsVerificationService verifications,
        TenantUserAccountStore accounts,
        CancellationToken cancellationToken)
    {
        // OpenIddict 已校验协议层面（授权类型、刷新令牌的签名 / 有效期 / 吊销）；这里只做业务校验与签发
        var request = httpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("令牌端点必须经由 OpenIddict 处理。");

        if (request.GrantType == SmsCodeGrantType)
        {
            var phone = PhoneNumber.Normalize((string?)request[PhoneParameter]);
            var code = (string?)request[CodeParameter];
            if (phone is null || string.IsNullOrWhiteSpace(code))
            {
                var errors = new List<FieldError>();
                if (phone is null)
                {
                    errors.Add(FieldError.Validation(PhoneParameter, "validation.required"));
                }

                if (string.IsNullOrWhiteSpace(code))
                {
                    errors.Add(FieldError.Validation(CodeParameter, "validation.required"));
                }

                return AppError.Validation(errors).ToHttpResult();
            }

            var verified = await verifications.VerifyAsync(phone, code.Trim(), cancellationToken).ConfigureAwait(false);
            if (verified.IsSuccess && httpContext.RequestServices.GetService<IAuditLog>() is { } audit)
            {
                // 登录记入操作日志（F-K10）；登录时租户上下文尚未建立，按账号所属租户写入
                var login = verified.Value;
                await audit.WriteForAsync(
                    login.TenantId,
                    login.UserId,
                    new AuditEntry
                    {
                        Category = AuditCategories.Auth,
                        Action = AuditActions.Login,
                        Detail = ReadDeviceId(httpContext) is { } device ? $"device={device}" : null,
                    },
                    cancellationToken).ConfigureAwait(false);
            }

            return verified.ToHttpResult(SignIn);
        }

        if (request.IsRefreshTokenGrantType())
        {
            var authenticated = await httpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ConfigureAwait(false);
            if (!Guid.TryParse(authenticated.Principal?.GetClaim(Claims.Subject), out var userId)
                || !Guid.TryParse(authenticated.Principal?.GetClaim(TenantClaimTypes.TenantId), out var tenantId))
            {
                return new AppError(AuthErrors.SessionExpired).ToHttpResult();
            }

            // 账号停用（或被移到其他租户）后会话立即失效，不再续期（PRD F-A05）
            var account = await accounts.FindActiveByUserIdAsync(userId, cancellationToken).ConfigureAwait(false);
            if (account is null || account.TenantId != tenantId)
            {
                return new AppError(AuthErrors.SessionExpired).ToHttpResult();
            }

            return SignIn(new TenantUserIdentity(account.TenantId, account.UserId));
        }

        // OpenIddict 只放行已启用的授权类型，走到这里说明装配有误
        throw new InvalidOperationException($"未处理的授权类型 {request.GrantType}。");
    }

    /// <summary>签发访问令牌（15 分钟）与刷新令牌（会话，固定 7 天、续期不延长）。</summary>
    private static IResult SignIn(TenantUserIdentity user)
    {
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.UserId.ToString());
        identity.SetClaim(TenantClaimTypes.TenantId, user.TenantId.ToString());
        identity.SetScopes(Scopes.OfflineAccess);

        // 租户只来自令牌（方案 §3.2）：sub 与 tenant_id 写入访问令牌，由应用层 TenantContextMiddleware 读取
        identity.SetDestinations(static claim => claim.Type is Claims.Subject or TenantClaimTypes.TenantId
            ? [Destinations.AccessToken]
            : []);

        return Results.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static string? ReadDeviceId(HttpContext httpContext)
    {
        var value = httpContext.Request.Headers[DeviceIdHeader].ToString().Trim();
        return value.Length == 0 ? null : value.Length > MaxDeviceIdLength ? value[..MaxDeviceIdLength] : value;
    }
}
