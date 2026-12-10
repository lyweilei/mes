namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 当前请求 / 作业的租户上下文（方案 §3.2），Scoped。租户标识只能从这里取（docs/standards/01 §5 T5）：
/// HTTP 请求中它只来自应用层校验过的令牌，绝不来自请求体、查询参数或请求头。
/// </summary>
/// <remarks>权限集、组织范围、时区随 BE-006 及权限内核逐步补充。</remarks>
public interface ITenantContext
{
    /// <summary>当前租户；未登录、平台运营账号或尚未初始化时为 <see langword="null"/>。</summary>
    Guid? TenantId { get; }

    /// <summary>当前用户（基础资料【用户】的 ID）；系统作业等无用户场景为 <see langword="null"/>。</summary>
    Guid? UserId { get; }

    /// <summary>是否已确定租户。</summary>
    bool IsResolved => TenantId is not null;
}

/// <summary>
/// 为当前作用域设定租户上下文。只允许内核与平台代码使用：令牌解析中间件、后台作业基类（T7）、租户开通；
/// 业务模块不得引用（架构测试强制），否则就可能从请求数据里取租户。
/// </summary>
public interface ITenantContextInitializer
{
    /// <summary>设定当前作用域的租户与用户。一个作用域只能服务一个租户：已设定为其他租户时抛出异常。</summary>
    void Initialize(Guid tenantId, Guid? userId);
}
