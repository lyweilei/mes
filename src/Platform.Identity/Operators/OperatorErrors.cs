using BuildingBlocks.Errors;

namespace Platform.Identity.Operators;

/// <summary>运营账号错误码（docs/standards/04 §5 ops）。</summary>
public static class OperatorErrors
{
    /// <summary>运营账号的手机号已存在（只在运营账号内唯一，与租户用户的手机号互不影响）。</summary>
    public static readonly ErrorCode PhoneDuplicated = new("ops.account.phone_duplicated", ErrorKind.BusinessRule);

    /// <summary>不能停用自己的账号，避免没有任何可用的超级管理员。</summary>
    public static readonly ErrorCode SelfDisable = new("ops.account.self_disable", ErrorKind.BusinessRule);

    /// <summary>不能停用最后一个启用的超级管理员，否则没有人能管理运营账号。</summary>
    public static readonly ErrorCode LastSuperAdmin = new("ops.account.last_super_admin", ErrorKind.BusinessRule);
}
