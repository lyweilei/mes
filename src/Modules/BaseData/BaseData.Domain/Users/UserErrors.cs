using BuildingBlocks.Errors;

namespace BaseData.Domain.Users;

/// <summary>用户的错误码（docs/standards/04 §5 basedata）。</summary>
public static class UserErrors
{
    /// <summary>租户管理员是开通租户时自动生成的唯一管理账号，不能停用（也不能删除）。</summary>
    public static readonly ErrorCode AdminProtected = new("basedata.user.admin_protected", ErrorKind.BusinessRule);

    /// <summary>新手机号与当前手机号相同，不需要换绑（BE-103）。</summary>
    public static readonly ErrorCode PhoneUnchanged = new("basedata.user.phone_unchanged", ErrorKind.BusinessRule);

    /// <summary>启用用户数已达购买数，不能再新增或启用用户（PRD F-O03）。参数：<c>used</c>、<c>limit</c>。</summary>
    public static readonly ErrorCode LimitReached = new("basedata.user.limit_reached", ErrorKind.BusinessRule);
}
