using System.Security.Cryptography;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Identity.Accounts;
using Platform.Identity.Operators;
using Platform.Identity.Sms;
using Platform.Kernel;
using Platform.Kernel.Data;
using Platform.Kernel.Errors;

namespace Platform.Identity.Wechat;

/// <summary>前端拼扫码二维码所需的参数（微信 <c>wxLogin.js</c> 的 appid / scope / redirect_uri / state）。</summary>
public sealed record WechatAuthorizeInfo(string AppId, string RedirectUri, string Scope, string State);

/// <summary>
/// 微信扫码登录（开放平台网站应用）：<c>authorize</c> 发 state → 前端展示二维码 → 微信回调前端带回 code + state →
/// <c>wechat_code</c> 授权类型换 openid 并登录；openid 未绑定账号时返回 <c>auth.wechat.not_bound</c> 与绑定凭据，
/// 用手机号 + 验证码走 <c>wechat_bind</c> 绑定后登录。openid 只能由服务端用 code 换取（PRD 已确认）。
/// state 与绑定凭据都是带有效期的数据保护令牌，不落库。
/// </summary>
[PlatformOperation]
internal sealed class WechatLoginService(
    SystemDbContext db,
    TenantUserAccountStore accounts,
    OperatorAccountStore operators,
    SmsVerificationService verifications,
    IWechatOAuthClient client,
    IDataProtectionProvider protection,
    IOptionsMonitor<PlatformIdentityOptions> options,
    TimeProvider timeProvider)
{
    private const string Scope = "snsapi_login";
    private const string OperatorStatePurpose = "ops.state";
    private const string OperatorBindPurpose = "ops.bind";

    /// <summary>Cookie 里放浏览器随机数的名字：state 绑定发起扫码的浏览器，防止登录 CSRF（把别人的 code + state 塞给受害者的浏览器）。</summary>
    public const string NonceCookie = "mes_wx_nonce";

    public const string OperatorNonceCookie = "mes_ops_wx_nonce";

    public static string NewNonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public Result<WechatAuthorizeInfo> Authorize(string nonce)
    {
        var settings = options.CurrentValue.WeChat;
        if (!settings.IsConfigured)
        {
            return AuthErrors.WechatNotConfigured;
        }

        var state = Protector("state").Protect(nonce, settings.TicketLifetime);
        return new WechatAuthorizeInfo(settings.AppId!, settings.RedirectUri!, Scope, state);
    }

    /// <summary>运营后台的二维码参数：回调地址用 <c>OperatorRedirectUri</c>，state 与租户的互不通用。</summary>
    public Result<WechatAuthorizeInfo> AuthorizeOperator(string nonce)
    {
        var settings = options.CurrentValue.WeChat;
        if (!settings.IsOperatorConfigured)
        {
            return AuthErrors.WechatNotConfigured;
        }

        var state = Protector(OperatorStatePurpose).Protect(nonce, settings.TicketLifetime);
        return new WechatAuthorizeInfo(settings.AppId!, settings.OperatorRedirectUri!, Scope, state);
    }

    /// <summary>运营后台扫码登录：openid 已绑定启用的运营账号则返回它，否则 <c>auth.wechat.not_bound</c> 与绑定凭据。</summary>
    public async Task<Result<OperatorAccount>> LoginOperatorAsync(string code, string state, string? nonce, CancellationToken cancellationToken)
    {
        if (!options.CurrentValue.WeChat.IsOperatorConfigured)
        {
            return AuthErrors.WechatNotConfigured;
        }

        if (!StateMatches(OperatorStatePurpose, state, nonce) || await client.ExchangeCodeAsync(code, cancellationToken).ConfigureAwait(false) is not { } identity)
        {
            return AuthErrors.WechatAuthorizeFailed;
        }

        if (await operators.FindActiveByOpenIdAsync(identity.OpenId, cancellationToken).ConfigureAwait(false) is { } account)
        {
            return account;
        }

        var ticket = Protector(OperatorBindPurpose).Protect(identity.OpenId, options.CurrentValue.WeChat.TicketLifetime);
        return new AppError(AuthErrors.WechatNotBound, new Dictionary<string, object?>(StringComparer.Ordinal) { ["bindTicket"] = ticket });
    }

    /// <summary>运营账号用手机号 + 运营验证码确认身份后绑定 openid（原先绑着这个 openid 的其他运营账号被解绑）并登录。</summary>
    public async Task<Result<OperatorAccount>> BindOperatorAsync(string bindTicket, string phone, string code, CancellationToken cancellationToken)
    {
        if (Unprotect(OperatorBindPurpose, bindTicket) is not { } openId)
        {
            return AuthErrors.WechatAuthorizeFailed;
        }

        var verified = await verifications.VerifyOperatorAsync(phone, code, cancellationToken).ConfigureAwait(false);
        if (verified.IsFailure)
        {
            return verified.Error;
        }

        var others = await db.Set<OperatorAccount>()
            .Where(item => item.WechatOpenId == openId && item.Id != verified.Value.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var other in others)
        {
            other.WechatOpenId = null;
        }

        var account = await db.Set<OperatorAccount>().SingleAsync(item => item.Id == verified.Value.Id, cancellationToken).ConfigureAwait(false);
        account.WechatOpenId = openId;
        account.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return account;
    }

    public async Task<Result<TenantUserIdentity>> LoginAsync(string code, string state, string? nonce, string? factoryCode, CancellationToken cancellationToken)
    {
        if (!options.CurrentValue.WeChat.IsConfigured)
        {
            return AuthErrors.WechatNotConfigured;
        }

        if (!StateMatches("state", state, nonce) || await client.ExchangeCodeAsync(code, cancellationToken).ConfigureAwait(false) is not { } identity)
        {
            return AuthErrors.WechatAuthorizeFailed;
        }

        var usable = await accounts.FindUsableByOpenIdAsync(identity.OpenId, factoryCode, cancellationToken).ConfigureAwait(false);
        if (usable.Count == 0)
        {
            var ticket = Protector("bind").Protect(identity.OpenId, options.CurrentValue.WeChat.TicketLifetime);
            return new AppError(AuthErrors.WechatNotBound, new Dictionary<string, object?>(StringComparer.Ordinal) { ["bindTicket"] = ticket });
        }

        if (usable.Count > 1)
        {
            // 微信的 code 只能换一次 openid：把已确认的 openid 封进凭据交给前端，补上工厂代码后凭它继续，不必重新扫码
            var ticket = Protector("bind").Protect(identity.OpenId, options.CurrentValue.WeChat.TicketLifetime);
            return new AppError(AuthErrors.LoginFactoryRequired, new Dictionary<string, object?>(StringComparer.Ordinal) { ["bindTicket"] = ticket });
        }

        return new TenantUserIdentity(usable[0].TenantId, usable[0].UserId);
    }

    /// <summary>扫码时手机号 / openid 命中多个工厂：用上次返回的凭据 + 工厂代码继续登录（凭据只证明扫码拿到的 openid，未绑定的 openid 登不进任何账号）。</summary>
    public async Task<Result<TenantUserIdentity>> LoginWithTicketAsync(string ticket, string factoryCode, CancellationToken cancellationToken)
    {
        if (Unprotect("bind", ticket) is not { } openId)
        {
            return AuthErrors.WechatAuthorizeFailed;
        }

        var usable = await accounts.FindUsableByOpenIdAsync(openId, factoryCode, cancellationToken).ConfigureAwait(false);
        return usable.Count switch
        {
            0 => AuthErrors.WechatAuthorizeFailed,
            1 => new TenantUserIdentity(usable[0].TenantId, usable[0].UserId),
            _ => AuthErrors.LoginFactoryRequired,
        };
    }

    /// <summary>用手机号 + 验证码确认身份，把扫码得到的 openid 绑定到该账号并登录。同租户里原先绑着这个 openid 的其他账号被解绑。</summary>
    public async Task<Result<TenantUserIdentity>> BindAccountAsync(string bindTicket, string phone, string code, string? factoryCode, CancellationToken cancellationToken)
    {
        if (Unprotect("bind", bindTicket) is not { } openId)
        {
            return AuthErrors.WechatAuthorizeFailed;
        }

        var verified = await verifications.VerifyAsync(phone, code, factoryCode, cancellationToken).ConfigureAwait(false);
        if (verified.IsFailure)
        {
            return verified.Error;
        }

        var identity = verified.Value;
        var others = await db.Set<TenantUserAccount>()
            .Where(item => item.TenantId == identity.TenantId && item.WechatOpenId == openId && item.UserId != identity.UserId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var other in others)
        {
            other.WechatOpenId = null;
        }

        var account = await db.Set<TenantUserAccount>().SingleAsync(item => item.UserId == identity.UserId, cancellationToken).ConfigureAwait(false);
        account.WechatOpenId = openId;
        account.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return identity;
    }

    /// <summary>state 有效、未过期，且其中的随机数与本浏览器 Cookie 里的一致（定长比较）。</summary>
    private bool StateMatches(string purpose, string state, string? nonce) =>
        !string.IsNullOrEmpty(nonce)
        && Unprotect(purpose, state) is { } inState
        && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(inState), System.Text.Encoding.UTF8.GetBytes(nonce));

    private ITimeLimitedDataProtector Protector(string purpose) =>
        protection.CreateProtector("Platform.Identity.Wechat." + purpose).ToTimeLimitedDataProtector();

    private string? Unprotect(string purpose, string value)
    {
        try
        {
            return Protector(purpose).Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
