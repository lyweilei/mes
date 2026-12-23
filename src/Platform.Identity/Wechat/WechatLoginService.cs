using System.Security.Cryptography;
using BuildingBlocks.Errors;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Platform.Identity.Accounts;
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
    SmsVerificationService verifications,
    IWechatOAuthClient client,
    IDataProtectionProvider protection,
    IOptionsMonitor<PlatformIdentityOptions> options,
    TimeProvider timeProvider)
{
    private const string Scope = "snsapi_login";

    public Result<WechatAuthorizeInfo> Authorize()
    {
        var settings = options.CurrentValue.WeChat;
        if (!settings.IsConfigured)
        {
            return AuthErrors.WechatNotConfigured;
        }

        var state = Protector("state").Protect(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), settings.TicketLifetime);
        return new WechatAuthorizeInfo(settings.AppId!, settings.RedirectUri!, Scope, state);
    }

    public async Task<Result<TenantUserIdentity>> LoginAsync(string code, string state, string? factoryCode, CancellationToken cancellationToken)
    {
        if (!options.CurrentValue.WeChat.IsConfigured)
        {
            return AuthErrors.WechatNotConfigured;
        }

        if (Unprotect("state", state) is null || await client.ExchangeCodeAsync(code, cancellationToken).ConfigureAwait(false) is not { } identity)
        {
            return AuthErrors.WechatAuthorizeFailed;
        }

        var usable = await accounts.FindUsableByOpenIdAsync(identity.OpenId, factoryCode, cancellationToken).ConfigureAwait(false);
        if (usable.Count == 0)
        {
            var ticket = Protector("bind").Protect(identity.OpenId, options.CurrentValue.WeChat.TicketLifetime);
            return new AppError(AuthErrors.WechatNotBound, new Dictionary<string, object?>(StringComparer.Ordinal) { ["bindTicket"] = ticket });
        }

        return usable.Count > 1
            ? AuthErrors.LoginFactoryRequired
            : new TenantUserIdentity(usable[0].TenantId, usable[0].UserId);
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
