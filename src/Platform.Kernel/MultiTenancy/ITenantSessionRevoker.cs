namespace Platform.Kernel.MultiTenancy;

/// <summary>
/// 让一个租户的全部登录会话立即失效（PRD F-O07：停用时已登录的会话立即失效）。实现在 <c>Platform.Identity</c>；
/// 运营后台停用租户、到期自动停用都经由它。
/// </summary>
public interface ITenantSessionRevoker
{
    /// <summary>下线租户下全部账号的全部会话，返回下线的会话个数。可重复调用（幂等）。</summary>
    Task<int> RevokeAllAsync(Guid tenantId, CancellationToken cancellationToken);
}
