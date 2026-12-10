namespace Platform.Kernel.MultiTenancy;

/// <summary><see cref="ITenantContext"/> 的默认实现：每个作用域一份，只能初始化为一个租户。</summary>
public sealed class TenantContext : ITenantContext, ITenantContextInitializer
{
    public Guid? TenantId { get; private set; }

    public Guid? UserId { get; private set; }

    public void Initialize(Guid tenantId, Guid? userId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("租户 ID 不能为空 GUID。", nameof(tenantId));
        }

        if (TenantId is not null && (TenantId != tenantId || UserId != userId))
        {
            throw new InvalidOperationException("租户上下文已初始化，一个作用域不能切换租户或用户。");
        }

        TenantId = tenantId;
        UserId = userId;
    }
}
