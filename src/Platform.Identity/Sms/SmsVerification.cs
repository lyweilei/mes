namespace Platform.Identity.Sms;

/// <summary>
/// 一次获取验证码的请求（平台层 <c>platform.sms_verification</c>）。被拒绝的请求（手机号不存在或已停用）也记一行，
/// 同样计入手机号、IP、设备的发送限流，防止借发送接口枚举手机号。
/// </summary>
internal sealed class SmsVerification
{
    public Guid Id { get; set; }

    public string Phone { get; set; } = string.Empty;

    /// <summary>账号所属租户；用于按租户统计短信用量（PRD F-A01 规则 4、F-O03）。请求被拒绝时为空。</summary>
    public Guid? TenantId { get; set; }

    /// <summary>验证码摘要（SHA-256，见 <see cref="SmsCodeHasher"/>）；为空表示没有发出短信。</summary>
    public byte[]? CodeHash { get; set; }

    public string? ClientIp { get; set; }

    public string? DeviceId { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    /// <summary>验证码过期时间；没有发出短信时为空。</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>已错误的次数。</summary>
    public int FailedAttempts { get; set; }

    /// <summary>验证成功（已用于登录）的时间；用过的验证码不能再用。</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    public bool IsSent => CodeHash is not null;
}
