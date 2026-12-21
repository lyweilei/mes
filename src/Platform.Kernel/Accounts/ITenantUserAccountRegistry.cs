using BuildingBlocks.Errors;

namespace Platform.Kernel.Accounts;

/// <summary>
/// 登录账号的维护入口（扩展点，实现在 <c>Platform.Identity</c>）：基础资料【用户】（BE-102）新增、停用、换绑手机号时经由它同步平台层账号，
/// 租户开通（BE-402）经由它创建管理员账号。放在内核，业务模块只依赖抽象而不依赖登录实现。
/// </summary>
public interface ITenantUserAccountRegistry
{
    /// <summary>登记账号。手机号已被<b>本租户</b>的任何账号（含已停用的）占用时返回 <c>auth.phone.occupied</c>，不显示占用方（PRD F-A06）；其他租户用同一手机号不受影响。</summary>
    Task<Result> RegisterAsync(Guid tenantId, Guid userId, string phone, CancellationToken cancellationToken);

    /// <summary>启用或停用账号。停用后不能登录、不能刷新令牌（PRD F-A05）。账号不存在返回 404。</summary>
    Task<Result> SetEnabledAsync(Guid userId, bool enabled, CancellationToken cancellationToken);

    /// <summary>撤销刚登记的账号（释放手机号）。只用于用户保存失败后的补偿；账号不存在视为成功。</summary>
    Task<Result> UnregisterAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>手机号是否已被该租户的任何账号（含已停用的）占用；默认视为未占用，登录实现覆盖。</summary>
    Task<bool> IsPhoneOccupiedAsync(Guid tenantId, string phone, CancellationToken cancellationToken) => Task.FromResult(false);
}
