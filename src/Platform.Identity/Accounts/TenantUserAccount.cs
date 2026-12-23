namespace Platform.Identity.Accounts;

/// <summary>
/// 租户用户的登录账号（平台层 <c>platform.tenant_user_account</c>）：手机号 → 租户 + 用户。
/// 手机号在租户内唯一，同一手机号可属于多个租户；登录按手机号查账号不以 tenant_id 开头，是「每个索引以 tenant_id 开头」的例外（方案 §3.6、docs/standards/06 §6）。
/// </summary>
/// <remarks>
/// 不是租户数据：登录链路在建立租户上下文之前就要按手机号查它，只能经由 <c>SystemDbContext</c> 访问。
/// 用户的其余资料（姓名、部门……）在基础资料【用户】（BE-102）中，本表只保留登录所需的最少字段。
/// </remarks>
internal sealed class TenantUserAccount
{
    public const string ActiveStatus = "active";
    public const string DisabledStatus = "disabled";

    public Guid Id { get; set; }

    /// <summary>所属租户（归属字段，不启用 RLS）。</summary>
    public Guid TenantId { get; set; }

    /// <summary>基础资料【用户】的 ID，令牌的 <c>sub</c>。</summary>
    public Guid UserId { get; set; }

    /// <summary>11 位手机号，租户内唯一。</summary>
    public string Phone { get; set; } = string.Empty;

    /// <summary><see cref="ActiveStatus"/> / <see cref="DisabledStatus"/>。</summary>
    public string Status { get; set; } = ActiveStatus;

    /// <summary>密码哈希（PBKDF2）；未设置密码为空。</summary>
    public string? PasswordHash { get; set; }

    /// <summary>连续输错密码次数，成功登录或锁定时清零。</summary>
    public int PasswordFailedAttempts { get; set; }

    /// <summary>密码登录被锁定到何时；未锁定为空。</summary>
    public DateTimeOffset? PasswordLockedUntil { get; set; }

    /// <summary>绑定的微信 openid（开放平台网站应用），租户内唯一；未绑定为空。</summary>
    public string? WechatOpenId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public bool IsActive => Status == ActiveStatus;
}
