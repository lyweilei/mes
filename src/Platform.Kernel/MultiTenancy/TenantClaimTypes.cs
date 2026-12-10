namespace Platform.Kernel.MultiTenancy;

/// <summary>访问令牌中承载租户上下文的声明类型（由 BE-006 登录签发）。</summary>
public static class TenantClaimTypes
{
    /// <summary>租户 ID。平台运营账号的令牌不含此声明。</summary>
    public const string TenantId = "tenant_id";

    /// <summary>用户 ID（OpenID Connect 标准声明 <c>sub</c>）。</summary>
    public const string UserId = "sub";
}
