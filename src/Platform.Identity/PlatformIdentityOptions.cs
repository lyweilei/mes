namespace Platform.Identity;

/// <summary>
/// 登录配置（配置节 <c>Identity</c>）。令牌时长与证书在启动时读取；<see cref="Sms"/> 中的限流参数即 PRD F-A01 所说的「系统参数」，
/// 通过 <c>IOptionsMonitor</c> 读取，修改配置后无需重启即生效。
/// </summary>
public sealed class PlatformIdentityOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Identity";

    /// <summary>令牌签发者。为空时取请求地址（开发环境）；部署在网关后面时必须配置为对外地址。</summary>
    public Uri? Issuer { get; set; }

    /// <summary>访问令牌有效期，默认 15 分钟（PRD F-A05）。</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>会话时长，即刷新令牌的固定有效期，默认 7 天（PRD F-A05）。从登录时起算，续期不延长。</summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>令牌签名证书（PKCS#12）。生产环境必填；开发、测试环境不配置时使用临时密钥（重启后已签发的令牌失效）。</summary>
    public CertificateOptions SigningCertificate { get; set; } = new();

    /// <summary>令牌加密证书（PKCS#12，刷新令牌加密用）。生产环境必填。</summary>
    public CertificateOptions EncryptionCertificate { get; set; } = new();

    /// <summary>短信验证码与发送限流。</summary>
    public SmsCodeOptions Sms { get; set; } = new();

    /// <summary>密码登录。</summary>
    public PasswordOptions Password { get; set; } = new();

    /// <summary>微信扫码登录（开放平台网站应用）。</summary>
    public WeChatOptions WeChat { get; set; } = new();

    /// <summary>运营后台账号（BE-401）。</summary>
    public OperatorOptions Operators { get; set; } = new();
}

/// <summary>运营后台账号的部署初始化（配置节 <c>Identity:Operators</c>）。</summary>
public sealed class OperatorOptions
{
    /// <summary>首个超级管理员的手机号。部署时配置，启动时若还没有任何超级管理员就创建一个；之后的运营账号由超级管理员在运营后台新增。</summary>
    public string? InitialSuperAdminPhone { get; set; }

    /// <summary>首个超级管理员的姓名，默认 admin。</summary>
    public string? InitialSuperAdminName { get; set; }
}

/// <summary>证书文件。</summary>
public sealed class CertificateOptions
{
    /// <summary>PKCS#12（.pfx）文件路径。</summary>
    public string? Path { get; set; }

    /// <summary>证书密码；从密钥管理注入，不写进配置文件。</summary>
    public string? Password { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Path);
}

/// <summary>短信验证码参数（PRD F-A01 规则 2、3）。</summary>
public sealed class SmsCodeOptions
{
    /// <summary>只写日志、不真正发短信的发送器名，仅限非生产环境。</summary>
    public const string LogSender = "Log";

    /// <summary>短信发送器。目前只有 <see cref="LogSender"/>；生产环境接入服务商后在此选择。</summary>
    public string Sender { get; set; } = LogSender;

    /// <summary>验证码有效期，默认 5 分钟。</summary>
    public TimeSpan CodeLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>同一验证码最多尝试次数，默认 5 次；用完后需重新获取。</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>同一手机号两次发送的最小间隔，默认 60 秒。</summary>
    public TimeSpan ResendInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>同一手机号每日发送上限，默认 10 次。</summary>
    public int PhoneDailyLimit { get; set; } = 10;

    /// <summary>同一 IP 每日发送上限（风控参数，由平台运营调整）。</summary>
    public int IpDailyLimit { get; set; } = 50;

    /// <summary>同一设备每日发送上限（风控参数，由平台运营调整）。设备标识来自请求头 <c>X-Device-Id</c>，未提供时不计。</summary>
    public int DeviceDailyLimit { get; set; } = 20;

    /// <summary>「每日」按此时区的自然日计算。</summary>
    public string TimeZone { get; set; } = "Asia/Shanghai";
}

/// <summary>密码登录的防暴力破解（配置节 <c>Identity:Password</c>）。</summary>
public sealed class PasswordOptions
{
    /// <summary>连续输错多少次锁定，默认 5。</summary>
    public int MaxFailedAttempts { get; set; } = 5;

    /// <summary>锁定时长，默认 15 分钟。</summary>
    public TimeSpan LockDuration { get; set; } = TimeSpan.FromMinutes(15);
}

/// <summary>
/// 微信开放平台「网站应用」扫码登录（配置节 <c>Identity:WeChat</c>）。AppId / AppSecret 未配置时扫码登录不可用（接口返回 <c>auth.wechat.not_configured</c>）。
/// AppSecret 只能放配置 / 密钥库，不得提交到仓库。
/// </summary>
public sealed class WeChatOptions
{
    public string? AppId { get; set; }

    public string? AppSecret { get; set; }

    /// <summary>微信回调地址（前端扫码回调页的完整地址，须与开放平台登记的授权回调域一致）。</summary>
    public string? RedirectUri { get; set; }

    /// <summary>运营后台扫码回调页的完整地址（须在同一开放平台应用的授权回调域内）；为空则运营后台不开放微信扫码。</summary>
    public string? OperatorRedirectUri { get; set; }

    public bool IsOperatorConfigured => IsConfigured && !string.IsNullOrWhiteSpace(OperatorRedirectUri);

    /// <summary>state 与绑定凭据的有效期，默认 10 分钟。</summary>
    public TimeSpan TicketLifetime { get; set; } = TimeSpan.FromMinutes(10);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(AppSecret) && !string.IsNullOrWhiteSpace(RedirectUri);
}
