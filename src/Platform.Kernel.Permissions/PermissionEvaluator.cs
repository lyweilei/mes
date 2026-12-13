using Microsoft.EntityFrameworkCore;
using Platform.Kernel.MultiTenancy;
using Platform.Kernel.Permissions.Domain;
using Platform.Kernel.Permissions.Persistence;

namespace Platform.Kernel.Permissions;

/// <summary>
/// 当前用户的有效权限计算（F-K07）：功能权限、数据范围、字段权限。Scoped：每个请求读一次库、请求内复用，
/// 不跨请求缓存，所以权限变更下一个请求即生效。
/// </summary>
internal sealed class PermissionEvaluator(PermissionsDbContext db, ITenantContext tenantContext, IOrganizationDirectory organization)
    : IPermissionService, IDataScopeProvider, IFieldAccessProvider, IRoleDirectory
{
    private Task<IReadOnlyList<Role>>? _roles;

    public async Task<EffectivePermissions> GetAsync(CancellationToken cancellationToken)
    {
        var roles = await LoadRolesAsync(cancellationToken).ConfigureAwait(false);
        if (roles.Count == 0)
        {
            return EffectivePermissions.None;
        }

        if (roles.Any(role => role.IsAdmin))
        {
            return new EffectivePermissions(true, new HashSet<string>());
        }

        return new EffectivePermissions(false, roles.SelectMany(role => role.Permissions).Select(item => item.PermissionCode).ToHashSet(StringComparer.Ordinal));
    }

    async Task<DataScope> IDataScopeProvider.GetAsync(string objectCode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectCode);

        var roles = await LoadRolesAsync(cancellationToken).ConfigureAwait(false);
        if (roles.Count == 0)
        {
            return DataScope.Nothing;
        }

        var kinds = roles
            .Select(role => role.IsAdmin
                ? DataScopeKind.All
                : role.DataScopes.FirstOrDefault(item => item.ObjectCode == objectCode)?.Scope ?? role.DefaultScope)
            .ToHashSet();
        return await ResolveAsync(kinds, cancellationToken).ConfigureAwait(false);
    }

    async Task<FieldAccess> IFieldAccessProvider.GetAsync(string objectCode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectCode);

        var roles = await LoadRolesAsync(cancellationToken).ConfigureAwait(false);
        if (roles.Count == 0 || roles.Any(role => role.IsAdmin))
        {
            return FieldAccess.Unrestricted;
        }

        // 每个角色没设置的字段按可编辑算；多个角色取最宽松的：只有每个角色都限制该字段时才受限，且取限制较轻的那个
        var perRole = roles.Select(role => role.FieldRules.Where(rule => rule.ObjectCode == objectCode).ToDictionary(rule => rule.FieldKey, rule => rule.Access, StringComparer.Ordinal)).ToList();
        var restrictions = new Dictionary<string, FieldAccessKind>(StringComparer.Ordinal);
        foreach (var key in perRole.SelectMany(rules => rules.Keys).Distinct(StringComparer.Ordinal))
        {
            if (perRole.TrueForAll(rules => rules.ContainsKey(key)))
            {
                restrictions[key] = perRole.Exists(rules => rules[key] == FieldAccessKind.ReadOnly) ? FieldAccessKind.ReadOnly : FieldAccessKind.Hidden;
            }
        }

        return restrictions.Count == 0 ? FieldAccess.Unrestricted : new FieldAccess(restrictions);
    }

    async Task<IReadOnlySet<Guid>> IRoleDirectory.GetCurrentUserRoleIdsAsync(CancellationToken cancellationToken) =>
        (await LoadRolesAsync(cancellationToken).ConfigureAwait(false)).Select(role => role.Id).ToHashSet();

    async Task<IReadOnlySet<Guid>> IRoleDirectory.GetRoleUserIdsAsync(Guid roleId, CancellationToken cancellationToken) =>
        (await db.ExecuteInTransactionAsync(
            token => db.RoleUsers.AsNoTracking().Where(item => item.RoleId == roleId).Select(item => item.UserId).ToListAsync(token),
            cancellationToken).ConfigureAwait(false)).ToHashSet();

    async Task<IReadOnlySet<Guid>> IRoleDirectory.GetPresetRoleUserIdsAsync(string presetKey, CancellationToken cancellationToken) =>
        (await db.ExecuteInTransactionAsync(
            token => (from role in db.Roles.AsNoTracking()
                      join member in db.RoleUsers.AsNoTracking() on role.Id equals member.RoleId
                      where role.PresetKey == presetKey
                      select member.UserId).ToListAsync(token),
            cancellationToken).ConfigureAwait(false)).ToHashSet();

    async Task<IReadOnlySet<Guid>> IRoleDirectory.GetExistingRoleIdsAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roleIds);
        if (roleIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var ids = roleIds.Distinct().ToList();
        var existing = await db.ExecuteInTransactionAsync(
            token => db.Roles.AsNoTracking().Where(role => ids.Contains(role.Id)).Select(role => role.Id).ToListAsync(token),
            cancellationToken).ConfigureAwait(false);
        return existing.ToHashSet();
    }

    internal async Task<DataScope> ResolveAsync(IReadOnlySet<DataScopeKind> kinds, CancellationToken cancellationToken)
    {
        if (kinds.Contains(DataScopeKind.All))
        {
            return DataScope.Everything;
        }

        var self = kinds.Contains(DataScopeKind.Self);
        var departments = new HashSet<Guid>();
        if (kinds.Contains(DataScopeKind.Department) || kinds.Contains(DataScopeKind.DepartmentAndChildren))
        {
            var own = await organization.GetUserDepartmentIdsAsync(tenantContext.UserId!.Value, cancellationToken).ConfigureAwait(false); // 有角色即有用户
            departments.UnionWith(own);
            if (kinds.Contains(DataScopeKind.DepartmentAndChildren) && own.Count > 0)
            {
                departments.UnionWith(await organization.ExpandWithDescendantsAsync([.. own], cancellationToken).ConfigureAwait(false));
            }
        }

        return new DataScope(false, self, departments);
    }

    private Task<IReadOnlyList<Role>> LoadRolesAsync(CancellationToken cancellationToken) =>
        _roles ??= LoadCoreAsync(cancellationToken);

    private async Task<IReadOnlyList<Role>> LoadCoreAsync(CancellationToken cancellationToken)
    {
        if (tenantContext is not { TenantId: not null, UserId: { } userId })
        {
            return [];
        }

        return await db.ExecuteInTransactionAsync<IReadOnlyList<Role>>(
            async token => await db.Roles.AsNoTracking()
                .Include(role => role.Permissions)
                .Include(role => role.DataScopes)
                .Include(role => role.FieldRules)
                .Where(role => role.Users.Any(item => item.UserId == userId))
                .AsSplitQuery()
                .ToListAsync(token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }
}
