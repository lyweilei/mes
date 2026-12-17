using Microsoft.EntityFrameworkCore;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions.Domain;
using Platform.Kernel.Permissions.Persistence;

namespace Platform.Kernel.Permissions;

/// <summary>
/// 预置角色的初始化与同步（开通租户时）。幂等：缺失的角色补建，已有预置角色的功能权限与默认范围按当前目录同步
/// （模块新增权限项后，对已开通的租户再执行一次即可）。
/// </summary>
internal sealed class RoleProvisioning(PermissionsDbContext db, PermissionCatalog catalog, ITenantContext tenantContext, TimeProvider timeProvider) : IRoleProvisioning
{
    public Task EnsurePresetRolesAsync(CancellationToken cancellationToken)
    {
        RequireTenant();
        return db.ExecuteInTransactionAsync(
            async token =>
            {
                // 同一租户并发开通：租户级排他锁，避免两个事务同时补建同一预置角色
                var key = $"kernel.preset_roles:{tenantContext.TenantId}";
                await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(hashtextextended({key}, 0))", token).ConfigureAwait(false);

                var existing = await db.Roles.Include(role => role.Permissions).Where(role => role.PresetKey != null).ToListAsync(token).ConfigureAwait(false);
                foreach (var presetKey in PresetRoles.All)
                {
                    var scope = PermissionCatalog.DefaultScopeOf(presetKey);
                    if (existing.Find(role => role.PresetKey == presetKey) is { } role)
                    {
                        role.SyncPresetPermissions(catalog.ForPreset(presetKey), scope);
                    }
                    else
                    {
                        db.Roles.Add(Role.CreatePreset(presetKey, scope, catalog.ForPreset(presetKey), timeProvider.GetUtcNow()));
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
            },
            cancellationToken);
    }

    public Task AddUserToPresetRoleAsync(string presetKey, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetKey);
        RequireTenant();
        return db.ExecuteInTransactionAsync(
            async token =>
            {
                var role = await db.Roles.Include(item => item.Users).SingleOrDefaultAsync(item => item.PresetKey == presetKey, token).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"预置角色 {presetKey} 尚未创建，请先调用 EnsurePresetRolesAsync。");
                role.AddUser(userId);
                await db.SaveChangesAsync(token).ConfigureAwait(false);
            },
            cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetPresetRoleUserIdsAsync(string presetKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetKey);
        RequireTenant();
        return await db.ExecuteInTransactionAsync<IReadOnlyList<Guid>>(
            async token =>
            {
                var role = await db.Roles.AsNoTracking().Include(item => item.Users).SingleOrDefaultAsync(item => item.PresetKey == presetKey, token).ConfigureAwait(false);
                return role is null ? [] : [.. role.Users.Select(user => user.UserId).Distinct()];
            },
            cancellationToken).ConfigureAwait(false);
    }

    private void RequireTenant()
    {
        if (!tenantContext.IsResolved)
        {
            throw new InvalidOperationException("初始化预置角色前必须确定租户上下文。");
        }
    }
}
