namespace Platform.Identity.Operators;

/// <summary>运营账号角色。</summary>
public static class OperatorRoles
{
    /// <summary>超级管理员：可新增、停用运营账号，查看平台操作日志。</summary>
    public const string SuperAdmin = "super_admin";

    /// <summary>运营人员：使用运营后台的业务功能（开通租户、配置包、用量等）。</summary>
    public const string Operator = "operator";

    public static IReadOnlyList<string> All { get; } = [SuperAdmin, Operator];
}

/// <summary>运营账号令牌里的声明类型与授权策略名。</summary>
public static class OperatorClaimTypes
{
    /// <summary>运营账号的角色。<b>只有运营账号的令牌带它</b>，且运营令牌不带 <c>tenant_id</c>：租户数据层因此拿不到租户，查不到任何租户数据。</summary>
    public const string Role = "ops_role";
}

/// <summary>运营后台的授权策略。</summary>
public static class OperatorPolicies
{
    /// <summary>任意启用的运营账号。</summary>
    public const string Operator = "ops.operator";

    /// <summary>仅超级管理员。</summary>
    public const string SuperAdmin = "ops.super_admin";
}

/// <summary>
/// 运营后台的平台层账号（<c>platform.ops_account</c>）。与租户用户账号（<c>platform.tenant_user_account</c>）是两套表、两个登录入口，
/// 互不影响；同一手机号可以既是运营账号又是某个租户的用户（PRD F-A08），所以这里的手机号唯一性只在本表内。
/// </summary>
internal sealed class OperatorAccount
{
    public const string ActiveStatus = "active";
    public const string DisabledStatus = "disabled";

    public Guid Id { get; set; }

    /// <summary>11 位手机号，本表内唯一。</summary>
    public string Phone { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary><see cref="OperatorRoles"/>。</summary>
    public string Role { get; set; } = OperatorRoles.Operator;

    /// <summary><see cref="ActiveStatus"/> / <see cref="DisabledStatus"/>。</summary>
    public string Status { get; set; } = ActiveStatus;

    /// <summary>密码哈希（PBKDF2）；未设置密码为空。</summary>
    public string? PasswordHash { get; set; }

    public int PasswordFailedAttempts { get; set; }

    public DateTimeOffset? PasswordLockedUntil { get; set; }

    /// <summary>绑定的微信开放平台 openid（扫码登录）；未绑定为空，全平台唯一。</summary>
    public string? WechatOpenId { get; set; }

    /// <summary>创建人；部署时初始化的首个超级管理员为空。</summary>
    public Guid? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public bool IsActive => Status == ActiveStatus;
}

/// <summary>平台操作日志（<c>platform.ops_audit_log</c>）：只追加，永久保留，不提供修改与删除。</summary>
internal sealed class OperatorAuditRecord
{
    public Guid Id { get; set; }

    /// <summary>操作人；系统动作为空。账号即使停用，日志也保留其标识。</summary>
    public Guid? OperatorId { get; set; }

    public string Action { get; set; } = string.Empty;

    public string? TargetType { get; set; }

    public string? TargetId { get; set; }

    public string? Detail { get; set; }

    public string? ClientIp { get; set; }

    public DateTimeOffset OccurredAt { get; set; }
}
