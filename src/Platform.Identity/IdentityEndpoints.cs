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
using Platform.Identity.Sessions;
using Platform.Identity.Sms;
using Platform.Identity.Wechat;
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
/// <param name="FactoryName">所属工厂名称；没有租户记录（本地开发租户）时为空。</param>
public sealed record CurrentUser(Guid UserId, Guid TenantId, string Phone, string? FactoryName = null);

/// <summary>设置 / 修改密码。</summary>
/// <param name="CurrentPassword">当前密码；尚未设置过密码时不需要。</param>
/// <param name="NewPassword">新密码：8~64 位，同时含字母与数字。</param>
public sealed record SetPasswordRequest(string? CurrentPassword, string? NewPassword);

/// <summary>忘记密码重置。</summary>
/// <param name="Phone">11 位手机号。</param>
/// <param name="Code">短信验证码（先经获取验证码接口发送）。</param>
/// <param name="NewPassword">新密码：8~64 位，同时含字母与数字。</param>
/// <param name="FactoryCode">工厂代码：手机号属于多个工厂时填写。</param>
public sealed record ResetPasswordRequest(string? Phone, string? Code, string? NewPassword, string? FactoryCode = null);

/// <summary>「下线其他会话」的结果。</summary>
/// <param name="Count">下线的会话个数。</param>
public sealed record RevokedSessions(int Count);

/// <summary>获取验证码的请求体。</summary>
/// <param name="Phone">11 位手机号。</param>
/// <param name="FactoryCode">工厂代码（可选）：手机号属于多个工厂时用来指定登录哪一个。</param>
public sealed record SendSmsCodeRequest(string? Phone, string? FactoryCode = null);

/// <summary>
/// 登录接口（PRD F-A01、F-A05）：
/// <list type="bullet">
/// <item><c>POST /api/auth/sms-codes</c> 获取验证码（JSON）。</item>
/// <item><c>POST /api/auth/token</c> OAuth 2.0 令牌端点（表单）：<c>grant_type=sms_code</c> 用手机号 + 验证码登录；<c>grant_type=refresh_token</c> 续期。</item>
/// <item><c>POST /api/auth/revoke</c> 吊销刷新令牌（退出登录），由 OpenIddict 直接处理。</item>
/// <item><c>GET /api/auth/me</c> 当前登录用户（需要令牌）。</item>
/// <item><c>GET /api/auth/sessions</c>、<c>DELETE /api/auth/sessions/{id}</c>、<c>DELETE /api/auth/sessions</c> 查看并下线本人的其他会话（BE-105，需要令牌）。</item>
/// </list>
/// </summary>
public static class IdentityEndpoints
{
    public const string RoutePrefix = "/api/auth";
    public const string SmsCodesRoute = RoutePrefix + "/sms-codes";
    public const string TokenRoute = RoutePrefix + "/token";
    public const string RevocationRoute = RoutePrefix + "/revoke";
    public const string CurrentUserRoute = RoutePrefix + "/me";
    public const string SessionsRoute = RoutePrefix + "/sessions";

    /// <summary>短信验证码登录的授权类型（OAuth 2.0 扩展授权，RFC 6749 §4.5）。</summary>
    public const string SmsCodeGrantType = "sms_code";

    /// <summary>手机号 + 密码登录的授权类型。</summary>
    public const string PasswordGrantType = "phone_password";

    /// <summary>微信扫码回调（code + state）登录的授权类型。</summary>
    public const string WechatCodeGrantType = "wechat_code";

    /// <summary>微信扫码后未绑定账号：用绑定凭据 + 手机号 + 验证码绑定并登录的授权类型。</summary>
    public const string WechatBindGrantType = "wechat_bind";

    public const string PasswordRoute = RoutePrefix + "/password";
    public const string PasswordResetRoute = RoutePrefix + "/password/reset";
    public const string WechatAuthorizeRoute = RoutePrefix + "/wechat/authorize";

    /// <summary>设备标识请求头，只用于设备维度的发送限流。</summary>
    public const string DeviceIdHeader = "X-Device-Id";

    private const string PhoneParameter = "phone";
    private const string CodeParameter = "code";
    private const string FactoryCodeParameter = "factory_code";
    private const string PasswordParameter = "password";
    private const string StateParameter = "state";
    private const string BindTicketParameter = "bind_ticket";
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

        group.MapPost("/password/reset", ResetPasswordAsync)
            .WithName("ResetPassword")
            .WithSummary("忘记密码：手机号 + 短信验证码重置密码，成功后该账号的全部会话下线")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/wechat/authorize", AuthorizeWechat)
            .WithName("GetWechatAuthorize")
            .WithSummary("微信扫码登录：二维码参数（appid / scope / redirect_uri / state）；未配置开放平台应用时返回 auth.wechat.not_configured")
            .Produces<WechatAuthorizeInfo>()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        endpoints.MapPut(PasswordRoute, SetPasswordAsync)
            .RequireAuthorization()
            .WithTags("auth")
            .WithName("SetPassword")
            .WithSummary("设置或修改本人密码：已有密码时须提供当前密码")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ExemptFromTenantIsolation("只按令牌中的用户修改其本人的平台层账号密码，不接受任何资源标识，不访问租户数据");

        // 需要令牌，不能放进上面的匿名路由组（AllowAnonymous 会覆盖 RequireAuthorization）
        endpoints.MapGet(CurrentUserRoute, GetCurrentUserAsync)
            .RequireAuthorization()
            .WithTags("auth")
            .WithName("GetCurrentUser")
            .WithSummary("当前登录用户")
            .Produces<CurrentUser>()
            .ExemptFromTenantIsolation("只按令牌中的用户读取其平台层账号，不接受任何资源标识，不访问租户数据");

        // 会话管理：只按令牌中的用户读写其本人的会话，不接受别人的标识（别人的会话 ID 一律 404）
        var sessions = endpoints.MapGroup(SessionsRoute)
            .RequireAuthorization()
            .WithTags("auth")
            .ExemptFromTenantIsolation("只按令牌中的用户读写其本人在平台层的会话（授权）；别人的会话标识按不存在处理，不访问租户数据");

        sessions.MapGet(string.Empty, ListSessionsAsync)
            .WithName("ListSessions")
            .WithSummary("本人当前有效的会话（各设备的登录），含是否当前会话")
            .Produces<IReadOnlyList<SessionInfo>>();

        sessions.MapDelete("/{id:guid}", RevokeSessionAsync)
            .WithName("RevokeSession")
            .WithSummary("下线本人的一个其他会话（立即失效；当前会话请用退出登录）")
            .Produces(StatusCodes.Status204NoContent);

        sessions.MapDelete(string.Empty, RevokeOtherSessionsAsync)
            .WithName("RevokeOtherSessions")
            .WithSummary("下线本人除当前会话外的全部会话，返回下线个数")
            .Produces<RevokedSessions>();

        return group;
    }

    private static IResult AuthorizeWechat(HttpContext httpContext, WechatLoginService wechat) =>
        AuthorizeWithNonce(httpContext, WechatLoginService.NonceCookie, RoutePrefix, wechat.Authorize);

    /// <summary>发 state 的同时把其中的随机数写进仅限本站的 HttpOnly Cookie，令牌端点要求二者一致（微信登录 CSRF 防护）。</summary>
    internal static IResult AuthorizeWithNonce(HttpContext httpContext, string cookieName, string path, Func<string, Result<WechatAuthorizeInfo>> authorize)
    {
        var nonce = WechatLoginService.NewNonce();
        var result = authorize(nonce);
        if (result.IsSuccess)
        {
            httpContext.Response.Cookies.Append(cookieName, nonce, new CookieOptions
            {
                HttpOnly = true,
                Secure = httpContext.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = path,
                MaxAge = TimeSpan.FromMinutes(15),
            });
        }

        return result.ToHttpResult();
    }

    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest? request, PasswordService passwords, CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(request?.Phone) is not { } phone || string.IsNullOrWhiteSpace(request?.Code))
        {
            return AppError.Validation(FieldError.Validation(PhoneParameter, "validation.required")).ToHttpResult();
        }

        var result = await passwords.ResetAsync(phone, request.Code.Trim(), request.FactoryCode?.Trim(), request.NewPassword, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.NoContent();
    }

    private static async Task<IResult> SetPasswordAsync(SetPasswordRequest? request, ITenantContext tenant, PasswordService passwords, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        var result = await passwords.SetAsync(userId, request?.CurrentPassword, request?.NewPassword, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.NoContent();
    }

    private static async Task<IResult> ListSessionsAsync(
        HttpContext httpContext, ITenantContext tenant, SessionService sessions, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return Results.Ok(await sessions.ListAsync(userId, httpContext.User.GetAuthorizationId(), cancellationToken).ConfigureAwait(false));
    }

    private static async Task<IResult> RevokeSessionAsync(
        Guid id, HttpContext httpContext, ITenantContext tenant, SessionService sessions, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        if (string.Equals(httpContext.User.GetAuthorizationId(), id.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            return new AppError(AuthErrors.SessionCurrent).ToHttpResult();
        }

        return await sessions.RevokeAsync(userId, id, cancellationToken).ConfigureAwait(false)
            ? Results.NoContent()
            : AppError.NotFound().ToHttpResult();
    }

    private static async Task<IResult> RevokeOtherSessionsAsync(
        HttpContext httpContext, ITenantContext tenant, SessionService sessions, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        var count = await sessions.RevokeOthersAsync(userId, httpContext.User.GetAuthorizationId(), cancellationToken).ConfigureAwait(false);
        return Results.Ok(new RevokedSessions(count));
    }

    internal static SessionOrigin OriginOf(HttpContext httpContext) =>
        new(ReadDeviceId(httpContext), httpContext.Connection.RemoteIpAddress?.ToString(), httpContext.Request.Headers.UserAgent.ToString());

    private static async Task<IResult> GetCurrentUserAsync(
        ITenantContext tenant,
        TenantUserAccountStore accounts,
        ITenantAccessPolicy tenantAccess,
        CancellationToken cancellationToken)
    {
        if (tenant is not { TenantId: { } tenantId, UserId: { } userId })
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        // 账号已停用（或被移到其他租户）：与续期一致按会话失效处理（PRD F-A05）
        var account = await accounts.FindActiveByUserIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (account is null || account.TenantId != tenantId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        var factoryName = await tenantAccess.FindFactoryNameAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new CurrentUser(account.UserId, account.TenantId, account.Phone, factoryName));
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

        var source = new SmsCodeRequest(phone, httpContext.Connection.RemoteIpAddress?.ToString(), ReadDeviceId(httpContext), request?.FactoryCode?.Trim());
        var result = await verifications.SendAsync(source, cancellationToken).ConfigureAwait(false);
        return result.ToHttpResult();
    }

    private static async Task<IResult> IssueTokenAsync(
        HttpContext httpContext,
        SmsVerificationService verifications,
        TenantUserAccountStore accounts,
        SessionService sessions,
        ITenantAccessPolicy tenantAccess,
        PasswordService passwords,
        WechatLoginService wechat,
        CancellationToken cancellationToken)
    {
        // OpenIddict 已校验协议层面（授权类型、刷新令牌的签名 / 有效期 / 吊销）；这里只做业务校验与签发
        var request = httpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("令牌端点必须经由 OpenIddict 处理。");

        if (request.GrantType is SmsCodeGrantType or PasswordGrantType or WechatCodeGrantType or WechatBindGrantType)
        {
            var verified = await AuthenticateAsync(request, httpContext.Request.Cookies[WechatLoginService.NonceCookie], verifications, passwords, wechat, cancellationToken).ConfigureAwait(false);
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

            if (verified.IsFailure)
            {
                return verified.Error.ToHttpResult();
            }

            // 每次验证码登录开一个新会话（BE-105）
            var sessionId = await sessions.StartAsync(verified.Value.UserId, OriginOf(httpContext), cancellationToken).ConfigureAwait(false);

            // 开会话之后再确认一次租户可用：停用与登录并发时，停用先于这里则撤销刚开的会话；停用晚于这里则它的下线会覆盖到这个会话
            if (!await tenantAccess.IsUsableAsync(verified.Value.TenantId, cancellationToken).ConfigureAwait(false))
            {
                await sessions.RevokeAsync(verified.Value.UserId, Guid.Parse(sessionId), cancellationToken).ConfigureAwait(false);
                return new AppError(AuthErrors.LoginUnavailable).ToHttpResult();
            }

            return SignIn(verified.Value, sessionId);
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

            // 续期沿用原会话；旧版本签发、没有会话的令牌在续期时补开一个
            var sessionId = authenticated.Principal?.GetAuthorizationId();
            var origin = OriginOf(httpContext);
            if (sessionId is null)
            {
                sessionId = await sessions.StartAsync(account.UserId, origin, cancellationToken).ConfigureAwait(false);
                if (!await tenantAccess.IsUsableAsync(account.TenantId, cancellationToken).ConfigureAwait(false))
                {
                    await sessions.RevokeAsync(account.UserId, Guid.Parse(sessionId), cancellationToken).ConfigureAwait(false);
                    return new AppError(AuthErrors.SessionExpired).ToHttpResult();
                }
            }
            else
            {
                await sessions.TouchAsync(sessionId, origin, cancellationToken).ConfigureAwait(false);
            }

            return SignIn(new TenantUserIdentity(account.TenantId, account.UserId), sessionId);
        }

        // 运营后台的授权类型（ops_sms_code）只能走运营入口（/ops-api/auth/token）
        return new AppError(CommonErrors.RequestInvalid, detail: $"不支持的授权类型 {request.GrantType}").ToHttpResult();
    }

    /// <summary>按授权类型校验凭据，返回账号身份：验证码、密码、微信扫码、微信绑定（扫码后未绑定账号）四种登录方式共用后面的会话与令牌签发。</summary>
    private static async Task<Result<TenantUserIdentity>> AuthenticateAsync(
        OpenIddictRequest request,
        string? wechatNonce,
        SmsVerificationService verifications,
        PasswordService passwords,
        WechatLoginService wechat,
        CancellationToken cancellationToken)
    {
        var factoryCode = ((string?)request[FactoryCodeParameter])?.Trim();
        var errors = new List<FieldError>();
        string? Required(string name, bool trim = true)
        {
            var value = (string?)request[name];
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(FieldError.Validation(name, "validation.required"));
                return null;
            }

            return trim ? value.Trim() : value;
        }

        string? PhoneOf()
        {
            var phone = PhoneNumber.Normalize((string?)request[PhoneParameter]);
            if (phone is null)
            {
                errors.Add(FieldError.Validation(PhoneParameter, "validation.required"));
            }

            return phone;
        }

        switch (request.GrantType)
        {
            case PasswordGrantType:
                {
                    var phone = PhoneOf();
                    var password = Required(PasswordParameter, trim: false);
                    return errors.Count > 0 ? AppError.Validation(errors) : await passwords.LoginAsync(phone!, password!, factoryCode, cancellationToken).ConfigureAwait(false);
                }

            case WechatCodeGrantType:
                {
                    if (!string.IsNullOrWhiteSpace((string?)request[BindTicketParameter]) && !string.IsNullOrWhiteSpace(factoryCode))
                    {
                        // 上一次扫码命中多个工厂：带着凭据与工厂代码继续
                        return await wechat.LoginWithTicketAsync(((string?)request[BindTicketParameter])!.Trim(), factoryCode, cancellationToken).ConfigureAwait(false);
                    }

                    var code = Required(CodeParameter);
                    var state = Required(StateParameter);
                    return errors.Count > 0 ? AppError.Validation(errors) : await wechat.LoginAsync(code!, state!, wechatNonce, factoryCode, cancellationToken).ConfigureAwait(false);
                }

            case WechatBindGrantType:
                {
                    var ticket = Required(BindTicketParameter);
                    var phone = PhoneOf();
                    var code = Required(CodeParameter);
                    return errors.Count > 0 ? AppError.Validation(errors) : await wechat.BindAccountAsync(ticket!, phone!, code!, factoryCode, cancellationToken).ConfigureAwait(false);
                }

            default:
                {
                    var phone = PhoneOf();
                    var code = Required(CodeParameter);
                    return errors.Count > 0 ? AppError.Validation(errors) : await verifications.VerifyAsync(phone!, code!, factoryCode, cancellationToken).ConfigureAwait(false);
                }
        }
    }

    /// <summary>签发访问令牌（15 分钟）与刷新令牌（会话，固定 7 天、续期不延长）。</summary>
    private static IResult SignIn(TenantUserIdentity user, string? sessionId)
    {
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.UserId.ToString());
        if (sessionId is not null)
        {
            // 令牌带着会话 ID（OpenIddict 私有声明，随访问令牌与刷新令牌一起走），吊销会话即令牌失效
            identity.SetAuthorizationId(sessionId);
        }

        identity.SetClaim(TenantClaimTypes.TenantId, user.TenantId.ToString());
        identity.SetScopes(Scopes.OfflineAccess);

        // 租户只来自令牌（方案 §3.2）：sub 与 tenant_id 写入访问令牌，由应用层 TenantContextMiddleware 读取
        identity.SetDestinations(static claim => claim.Type is Claims.Subject or TenantClaimTypes.TenantId
            ? [Destinations.AccessToken]
            : []);

        return Results.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    internal static string? ReadDeviceId(HttpContext httpContext)
    {
        var value = httpContext.Request.Headers[DeviceIdHeader].ToString().Trim();
        return value.Length == 0 ? null : value.Length > MaxDeviceIdLength ? value[..MaxDeviceIdLength] : value;
    }
}
