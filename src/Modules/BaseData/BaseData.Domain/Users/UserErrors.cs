using BuildingBlocks.Errors;

namespace BaseData.Domain.Users;

/// <summary>用户的错误码（docs/standards/04 §5 basedata）。</summary>
public static class UserErrors
{
    /// <summary>租户管理员是开通租户时自动生成的唯一管理账号，不能停用（也不能删除）。</summary>
    public static readonly ErrorCode AdminProtected = new("basedata.user.admin_protected", ErrorKind.BusinessRule);
}
