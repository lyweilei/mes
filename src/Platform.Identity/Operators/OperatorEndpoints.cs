using System.Security.Claims;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Platform.Identity.Accounts;
using Platform.Identity.Sessions;
using Platform.Identity.Sms;
using Platform.Identity.Wechat;
using Platform.Kernel.Accounts;
using Platform.Kernel.Errors;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Web;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Platform.Identity.Operators;

/// <summary>
/// 运营后台账号与登录接口（BE-401，PRD F-A08），挂在 <c>/ops-api</c> 下，与租户的 <c>/api/auth</c> 是两个入口：
/// <list type="bullet">
/// <item><c>POST /ops-api/auth/sms-codes</c> 获取验证码（匿名）。</item>
/// <item><c>POST /ops-api/auth/token</c> 令牌端点（表单）：<c>grant_type=ops_sms_code</c> 手机号 + 验证码登录；<c>grant_type=refresh_token</c> 续期。</item>
/// <item><c>POST /ops-api/auth/revoke</c> 吊销刷新令牌（退出登录），由 OpenIddict 直接处理。</item>
/// <item><c>GET /ops-api/auth/me</c> 当前运营账号。</item>
/// <item><c>/ops-api/accounts</c> 运营账号的列表、新增、启用、停用（仅超级管理员）。</item>
/// <item><c>GET /ops-api/audit-logs</c> 平台操作日志（仅超级管理员）。</item>
/// </list>
/// 运营令牌不带 <c>tenant_id</c> 而带 <c>ops_role</c>：租户数据层拿不到租户，查不到任何租户数据；租户令牌没有 <c>ops_role</c>，进不了这里。
/// </summary>
public static class OperatorEndpoints
{
    public const string RoutePrefix = "/ops-api";
    public const string SmsCodesRoute = RoutePrefix + "/auth/sms-codes";
    public const string TokenRoute = RoutePrefix + "/auth/token";
    public const string RevocationRoute = RoutePrefix + "/auth/revoke";
    public const string CurrentOperatorRoute = RoutePrefix + "/auth/me";
    public const string AccountsRoute = RoutePrefix + "/accounts";
    public const string AuditLogsRoute = RoutePrefix + "/audit-logs";

    /// <summary>运营账号短信验证码登录的授权类型（OAuth 2.0 扩展授权）。</summary>
    public const string SmsCodeGrantType = "ops_sms_code";

    /// <summary>运营后台手机号 + 密码登录的授权类型。</summary>
    public const string PasswordGrantType = "ops_phone_password";

    public const string PasswordRoute = RoutePrefix + "/auth/password";
    public const string WechatAuthorizeRoute = RoutePrefix + "/auth/wechat/authorize";

    /// <summary>运营后台微信扫码登录 / 扫码后绑定运营账号的授权类型。</summary>
    public const string WechatCodeGrantType = "ops_wechat_code";

    public const string WechatBindGrantType = "ops_wechat_bind";

    private const string PhoneParameter = "phone";
    private const string CodeParameter = "code";

    /// <summary>映射运营后台的账号与登录接口。</summary>
    public static IEndpointConventionBuilder MapPlatformOperators(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var auth = endpoints.MapGroup(RoutePrefix + "/auth")
            .AllowAnonymous()
            .WithTags("ops-auth")
            .ExemptFromTenantIsolation("运营登录链路读写平台层运营账号与验证码，不访问租户数据（方案 §3.6）");

        auth.MapPost("/sms-codes", SendSmsCodeAsync)
            .WithName("SendOperatorSmsCode")
            .WithSummary("运营后台：获取登录验证码")
            .Produces<SmsCodeSent>()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        auth.MapPost("/token", IssueTokenAsync)
            .WithName("IssueOperatorToken")
            .WithSummary("运营后台：验证码登录或刷新令牌（OAuth 2.0 令牌端点，application/x-www-form-urlencoded）")
            .ExcludeFromDescription();

        auth.MapGet("/wechat/authorize", (HttpContext httpContext, WechatLoginService wechat) =>
                IdentityEndpoints.AuthorizeWithNonce(httpContext, WechatLoginService.OperatorNonceCookie, RoutePrefix + "/auth", wechat.AuthorizeOperator))
            .WithName("GetOperatorWechatAuthorize")
            .WithSummary("运营后台：微信扫码登录的二维码参数；未配置时返回 auth.wechat.not_configured")
            .Produces<WechatAuthorizeInfo>()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        auth.MapPost("/password/reset", ResetPasswordAsync)
            .WithName("ResetOperatorPassword")
            .WithSummary("运营后台：忘记密码，手机号 + 运营验证码重置密码，成功后全部会话下线")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        endpoints.MapPut(PasswordRoute, SetPasswordAsync)
            .RequireAuthorization(OperatorPolicies.Operator)
            .WithTags("ops-auth")
            .WithName("SetOperatorPassword")
            .WithSummary("运营后台：设置或修改本人密码，已有密码时须提供当前密码")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ExemptFromTenantIsolation("只按令牌中的运营账号修改其本人的平台层账号密码，不接受任何资源标识，不访问租户数据");

        // 需要令牌，不能放进上面的匿名路由组（AllowAnonymous 会覆盖 RequireAuthorization）
        endpoints.MapGet(CurrentOperatorRoute, GetCurrentOperatorAsync)
            .RequireAuthorization(OperatorPolicies.Operator)
            .WithTags("ops-auth")
            .WithName("GetCurrentOperator")
            .WithSummary("运营后台：当前登录的运营账号")
            .Produces<OperatorAccountDto>()
            .ExemptFromTenantIsolation("只按令牌中的运营账号读取其平台层账号，不接受任何资源标识，不访问租户数据");

        var accounts = endpoints.MapGroup(AccountsRoute)
            .RequireAuthorization(OperatorPolicies.SuperAdmin)
            .WithTags("ops-accounts")
            .ExemptFromTenantIsolation("运营账号属于平台层，不属于任何租户，不访问租户数据");

        accounts.MapGet(string.Empty, ListAccountsAsync)
            .WithName("ListOperatorAccounts")
            .WithSummary("运营账号列表")
            .Produces<OperatorPage<OperatorAccountDto>>();

        accounts.MapPost(string.Empty, CreateAccountAsync)
            .WithName("CreateOperatorAccount")
            .WithSummary("新增运营账号")
            .Produces<OperatorAccountDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        accounts.MapPost("/{id:guid}/disable", DisableAccountAsync)
            .WithName("DisableOperatorAccount")
            .WithSummary("停用运营账号：不能再登录，其全部会话立即失效；不能停用自己")
            .Produces<OperatorAccountDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        accounts.MapPost("/{id:guid}/enable", EnableAccountAsync)
            .WithName("EnableOperatorAccount")
            .WithSummary("启用运营账号")
            .Produces<OperatorAccountDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapGet(AuditLogsRoute, ListAuditLogsAsync)
            .RequireAuthorization(OperatorPolicies.SuperAdmin)
            .WithTags("ops-audit-logs")
            .WithName("ListOperatorAuditLogs")
            .WithSummary("平台操作日志（永久保留，只读）")
            .Produces<OperatorPage<OperatorAuditLogDto>>()
            .ExemptFromTenantIsolation("平台操作日志属于平台层，不属于任何租户，不访问租户数据");

        return auth;
    }

    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest? request, PasswordService passwords, CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(request?.Phone) is not { } phone || string.IsNullOrWhiteSpace(request?.Code))
        {
            return AppError.Validation(FieldError.Validation(PhoneParameter, "validation.required")).ToHttpResult();
        }

        var result = await passwords.ResetOperatorAsync(phone, request.Code.Trim(), request.NewPassword, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.NoContent();
    }

    private static async Task<IResult> SetPasswordAsync(SetPasswordRequest? request, HttpContext httpContext, PasswordService passwords, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(httpContext.User.FindFirstValue("sub"), out var operatorId))
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        var result = await passwords.SetOperatorAsync(operatorId, request?.CurrentPassword, request?.NewPassword, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.NoContent();
    }

    private static async Task<IResult> SendSmsCodeAsync(
        SendSmsCodeRequest? request, HttpContext httpContext, SmsVerificationService verifications, CancellationToken cancellationToken)
    {
        if (PhoneNumber.Normalize(request?.Phone) is not { } phone)
        {
            return AppError.Validation(FieldError.Validation(PhoneParameter, string.IsNullOrWhiteSpace(request?.Phone) ? "validation.required" : "validation.pattern"))
                .ToHttpResult();
        }

        var source = new SmsCodeRequest(phone, httpContext.Connection.RemoteIpAddress?.ToString(), IdentityEndpoints.ReadDeviceId(httpContext));
        return (await verifications.SendOperatorLoginAsync(source, cancellationToken).ConfigureAwait(false)).ToHttpResult();
    }

    private static async Task<IResult> IssueTokenAsync(
        HttpContext httpContext,
        SmsVerificationService verifications,
        OperatorAccountStore accounts,
        OperatorAuditLogger audit,
        SessionService sessions,
        PasswordService passwords,
        WechatLoginService wechat,
        CancellationToken cancellationToken)
    {
        var request = httpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("令牌端点必须经由 OpenIddict 处理。");

        if (request.GrantType is SmsCodeGrantType or PasswordGrantType or WechatCodeGrantType or WechatBindGrantType)
        {
            var phone = PhoneNumber.Normalize((string?)request[PhoneParameter]);
            var isPassword = request.GrantType == PasswordGrantType;
            var secretName = isPassword ? "password" : CodeParameter;
            var code = (string?)request[secretName];
            if (request.GrantType == WechatCodeGrantType)
            {
                // 扫码回调：只有 code + state，没有手机号
                phone = "wechat";
            }

            if (phone is null || string.IsNullOrWhiteSpace(code))
            {
                var errors = new List<FieldError>();
                if (phone is null)
                {
                    errors.Add(FieldError.Validation(PhoneParameter, "validation.required"));
                }

                if (string.IsNullOrWhiteSpace(code))
                {
                    errors.Add(FieldError.Validation(secretName, "validation.required"));
                }

                return AppError.Validation(errors).ToHttpResult();
            }

            var verified = request.GrantType switch
            {
                PasswordGrantType => await passwords.LoginOperatorAsync(phone, code, cancellationToken).ConfigureAwait(false),
                WechatCodeGrantType => await wechat.LoginOperatorAsync(code.Trim(), (string?)request["state"] ?? string.Empty, httpContext.Request.Cookies[WechatLoginService.OperatorNonceCookie], cancellationToken).ConfigureAwait(false),
                WechatBindGrantType => await wechat.BindOperatorAsync((string?)request["bind_ticket"] ?? string.Empty, phone, code.Trim(), cancellationToken).ConfigureAwait(false),
                _ => await verifications.VerifyOperatorAsync(phone, code.Trim(), cancellationToken).ConfigureAwait(false),
            };
            if (verified.IsFailure)
            {
                return verified.Error.ToHttpResult();
            }

            var account = verified.Value;
            var sessionId = await accounts.StartSessionAsync(account.Id, IdentityEndpoints.OriginOf(httpContext), cancellationToken).ConfigureAwait(false);
            if (sessionId is null)
            {
                // 验证码通过后、开会话前账号被停用
                return new AppError(AuthErrors.LoginUnavailable).ToHttpResult();
            }

            // 登录记入平台操作日志（F-A08）
            var device = IdentityEndpoints.ReadDeviceId(httpContext);
            await audit.WriteAsync(
                account.Id,
                new OperatorAuditEntry(OperatorAuditActions.Login, OperatorAccountStore.AccountTargetType, account.Id.ToString(), device is null ? null : $"device={device}"),
                cancellationToken).ConfigureAwait(false);
            return SignIn(account, sessionId);
        }

        if (request.IsRefreshTokenGrantType())
        {
            var authenticated = await httpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ConfigureAwait(false);

            // 只续运营账号自己的令牌：带租户声明的（租户用户的刷新令牌）不在这里续期
            if (!Guid.TryParse(authenticated.Principal?.GetClaim(Claims.Subject), out var accountId)
                || authenticated.Principal?.GetClaim(OperatorClaimTypes.Role) is null
                || authenticated.Principal.GetClaim(TenantClaimTypes.TenantId) is not null)
            {
                return new AppError(AuthErrors.SessionExpired).ToHttpResult();
            }

            // 账号停用后会话立即失效，不再续期；角色以数据库为准
            var account = await accounts.FindActiveByIdAsync(accountId, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                return new AppError(AuthErrors.SessionExpired).ToHttpResult();
            }

            var sessionId = authenticated.Principal.GetAuthorizationId();
            var origin = IdentityEndpoints.OriginOf(httpContext);
            if (sessionId is null)
            {
                sessionId = await accounts.StartSessionAsync(account.Id, origin, cancellationToken).ConfigureAwait(false);
                if (sessionId is null)
                {
                    return new AppError(AuthErrors.SessionExpired).ToHttpResult();
                }
            }
            else
            {
                await sessions.TouchAsync(sessionId, origin, cancellationToken).ConfigureAwait(false);
            }

            return SignIn(account, sessionId);
        }

        // 租户登录的授权类型（sms_code）不能用在运营入口
        return new AppError(CommonErrors.RequestInvalid, detail: $"运营后台不支持授权类型 {request.GrantType}").ToHttpResult();
    }

    /// <summary>签发访问令牌：只带 <c>sub</c>（运营账号 ID）与 <c>ops_role</c>，<b>没有 <c>tenant_id</c></b>。</summary>
    private static IResult SignIn(OperatorAccount account, string sessionId)
    {
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, account.Id.ToString());
        identity.SetClaim(OperatorClaimTypes.Role, account.Role);
        identity.SetAuthorizationId(sessionId);
        identity.SetScopes(Scopes.OfflineAccess);
        identity.SetDestinations(static claim => claim.Type is Claims.Subject or OperatorClaimTypes.Role
            ? [Destinations.AccessToken]
            : []);

        return Results.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> GetCurrentOperatorAsync(HttpContext httpContext, OperatorAccountStore accounts, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } accountId
            || await accounts.FindActiveByIdAsync(accountId, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        return Results.Ok(OperatorAccountStore.ToDto(account));
    }

    private static async Task<IResult> ListAccountsAsync(int? page, int? pageSize, OperatorAccountStore accounts, CancellationToken cancellationToken) =>
        Results.Ok(await accounts.ListAsync(page, pageSize, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> CreateAccountAsync(
        CreateOperatorAccountRequest? request, HttpContext httpContext, OperatorAccountStore accounts, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        if (request is null)
        {
            return new AppError(CommonErrors.RequestInvalid).ToHttpResult();
        }

        var result = await accounts.CreateAsync(actorId, request, cancellationToken).ConfigureAwait(false);
        return result.IsFailure
            ? result.Error.ToHttpResult()
            : Results.Created($"{AccountsRoute}/{result.Value.Id}", result.Value);
    }

    private static Task<IResult> DisableAccountAsync(Guid id, HttpContext httpContext, OperatorAccountStore accounts, CancellationToken cancellationToken) =>
        SetEnabledAsync(id, enabled: false, httpContext, accounts, cancellationToken);

    private static Task<IResult> EnableAccountAsync(Guid id, HttpContext httpContext, OperatorAccountStore accounts, CancellationToken cancellationToken) =>
        SetEnabledAsync(id, enabled: true, httpContext, accounts, cancellationToken);

    private static async Task<IResult> SetEnabledAsync(Guid id, bool enabled, HttpContext httpContext, OperatorAccountStore accounts, CancellationToken cancellationToken)
    {
        if (ActorIdOf(httpContext) is not { } actorId)
        {
            return new AppError(AuthErrors.SessionExpired).ToHttpResult();
        }

        var result = await accounts.SetEnabledAsync(actorId, id, enabled, cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error.ToHttpResult() : Results.Ok(result.Value);
    }

    private static async Task<IResult> ListAuditLogsAsync(
        Guid? operatorId, string? action, int? page, int? pageSize, OperatorAuditLogger audit, CancellationToken cancellationToken) =>
        Results.Ok(await audit.ListAsync(operatorId, action, page, pageSize, cancellationToken).ConfigureAwait(false));

    private static Guid? ActorIdOf(HttpContext httpContext) =>
        Guid.TryParse(httpContext.User.FindFirstValue(Claims.Subject), out var id) ? id : null;
}
