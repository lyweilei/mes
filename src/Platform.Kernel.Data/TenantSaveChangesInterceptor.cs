using BuildingBlocks.MultiTenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Platform.Kernel.Data;

/// <summary>
/// 保存前为新增的租户实体填写 <c>tenant_id</c>（docs/standards/06 §5「由拦截器自动填写，业务代码不碰」），
/// 并拒绝跨租户写入：没有租户上下文、或实体已带有其他租户时直接抛出异常。
/// </summary>
internal sealed class TenantSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Apply(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Apply(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private static void Apply(DbContext? context)
    {
        if (context is not TenantDbContext tenantDbContext)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<ITenantOwned>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    var tenantId = tenantDbContext.TenantContext.TenantId
                        ?? throw new InvalidOperationException($"没有租户上下文，不能新增 {entry.Metadata.ClrType.Name}。");
                    var property = entry.Property(nameof(ITenantOwned.TenantId));
                    var existing = (Guid)property.CurrentValue!; // TenantId 是不可空的 Guid
                    if (existing != Guid.Empty && existing != tenantId)
                    {
                        throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} 已属于其他租户，不能在当前租户下新增。");
                    }

                    property.CurrentValue = tenantId;
                    break;

                case EntityState.Modified or EntityState.Deleted when tenantDbContext.TenantContext.TenantId != entry.Entity.TenantId:
                    // 正常路径下全局过滤器 + RLS 已保证加载不到其他租户的数据；这里兜住手工 Attach 的情况
                    throw new InvalidOperationException($"不能修改或删除其他租户的 {entry.Metadata.ClrType.Name}。");
            }
        }
    }
}
