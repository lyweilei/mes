using BuildingBlocks.Errors;

namespace Platform.Kernel.Errors;

/// <summary>登录与会话错误码（docs/standards/04 §5 auth）。</summary>
public static class AuthErrors
{
    /// <summary>未登录或令牌失效；框架返回的 401 一律映射为它。刷新令牌时账号已停用也返回它（会话随账号失效，PRD F-A05）。</summary>
    public static readonly ErrorCode SessionExpired = new("auth.session.expired", ErrorKind.Unauthorized);

    /// <summary>要下线的是当前正在使用的会话：请用退出登录（BE-105）。</summary>
    public static readonly ErrorCode SessionCurrent = new("auth.session.current", ErrorKind.BusinessRule);

    /// <summary>手机号不存在或账号已停用：两种情况同一个错误码、同一句文案，不暴露差异（PRD F-A01 规则 1）。</summary>
    public static readonly ErrorCode LoginUnavailable = new("auth.login.unavailable", ErrorKind.BusinessRule);

    /// <summary>同一手机号在多个租户有可用账号，需要再提供工厂代码才能确定登录哪一个。</summary>
    public static readonly ErrorCode LoginFactoryRequired = new("auth.login.factory_required", ErrorKind.BusinessRule);

    /// <summary>手机号或密码不正确（含账号不存在、尚未设置密码）：同一个错误码，不暴露差异。</summary>
    public static readonly ErrorCode PasswordInvalid = new("auth.password.invalid", ErrorKind.BusinessRule);

    /// <summary>连续输错密码次数过多，账号的密码登录被暂时锁定；验证码登录不受影响。</summary>
    public static readonly ErrorCode PasswordLocked = new("auth.password.locked", ErrorKind.BusinessRule);

    /// <summary>微信扫码的账号尚未绑定：错误参数里带 <c>bindTicket</c>，用手机号 + 验证码完成绑定。</summary>
    public static readonly ErrorCode WechatNotBound = new("auth.wechat.not_bound", ErrorKind.BusinessRule);

    /// <summary>微信授权失败：state 无效或过期、授权码被微信拒绝。</summary>
    public static readonly ErrorCode WechatAuthorizeFailed = new("auth.wechat.authorize_failed", ErrorKind.BusinessRule);

    /// <summary>尚未配置微信开放平台网站应用，微信扫码登录不可用。</summary>
    public static readonly ErrorCode WechatNotConfigured = new("auth.wechat.not_configured", ErrorKind.BusinessRule);

    /// <summary>验证码错误，或没有可用的验证码（未获取、已使用、已被新验证码取代）。</summary>
    public static readonly ErrorCode SmsCodeInvalid = new("auth.sms.code_invalid", ErrorKind.BusinessRule);

    /// <summary>验证码已过期（PRD F-A01 规则 2：有效期 5 分钟）。</summary>
    public static readonly ErrorCode SmsCodeExpired = new("auth.sms.code_expired", ErrorKind.BusinessRule);

    /// <summary>同一验证码错误次数达到上限，需重新获取（PRD F-A01 规则 2：最多尝试 5 次）。</summary>
    public static readonly ErrorCode SmsAttemptsExceeded = new("auth.sms.attempts_exceeded", ErrorKind.BusinessRule);

    /// <summary>同一手机号发送间隔未到（PRD F-A01 规则 3：60 秒 1 次）。参数 <c>seconds</c>：还需等待的秒数。</summary>
    public static readonly ErrorCode SmsRateLimited = new("auth.sms.rate_limited", ErrorKind.RateLimited);

    /// <summary>同一手机号、IP 或设备当日发送次数已达上限（PRD F-A01 规则 3）。</summary>
    public static readonly ErrorCode SmsDailyLimitReached = new("auth.sms.daily_limit_reached", ErrorKind.RateLimited);

    /// <summary>手机号已被本租户的其他账号占用（同一手机号可以同时属于不同租户）；不显示占用方。</summary>
    public static readonly ErrorCode PhoneOccupied = new("auth.phone.occupied", ErrorKind.BusinessRule);
}
