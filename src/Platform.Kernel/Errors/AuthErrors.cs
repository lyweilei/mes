using BuildingBlocks.Errors;

namespace Platform.Kernel.Errors;

/// <summary>登录与会话错误码（docs/standards/04 §5 auth）。随 BE-006 补齐其余错误码。</summary>
public static class AuthErrors
{
    /// <summary>未登录或令牌失效；框架返回的 401 一律映射为它。</summary>
    public static readonly ErrorCode SessionExpired = new("auth.session.expired", ErrorKind.Unauthorized);
}
