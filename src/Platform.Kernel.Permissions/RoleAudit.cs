using System.Text.Json;
using Platform.Kernel.Auditing;
using Platform.Kernel.Data;
using Platform.Kernel.Permissions.Domain;
using Platform.Kernel.Permissions.Persistence;

namespace Platform.Kernel.Permissions;

/// <summary>
/// 角色变更的操作日志（F-K10「权限变更」，ADR 0033）。角色的权限、数据范围、字段规则、成员在子表里，
/// 拦截器看不到整体变化，所以这里对修改前后的角色快照做差，与业务写入同事务记一条日志。
/// </summary>
internal static class RoleAudit
{
    public const string ObjectCode = "kernel.role";

    /// <summary>角色当前的可审计内容：字段键 → 值（标量或有序数组）。</summary>
    public static IReadOnlyDictionary<string, JsonElement> Snapshot(Role role) => new Dictionary<string, JsonElement>(StringComparer.Ordinal)
    {
        ["name"] = JsonSerializer.SerializeToElement(role.Name),
        ["description"] = JsonSerializer.SerializeToElement(role.Description),
        ["defaultScope"] = JsonSerializer.SerializeToElement(PermissionsDbContext.ScopeToStore(role.DefaultScope)),
        ["permissions"] = JsonSerializer.SerializeToElement(role.Permissions.Select(item => item.PermissionCode).Order(StringComparer.Ordinal)),
        ["dataScopes"] = JsonSerializer.SerializeToElement(role.DataScopes
            .OrderBy(item => item.ObjectCode, StringComparer.Ordinal)
            .Select(item => $"{item.ObjectCode}:{PermissionsDbContext.ScopeToStore(item.Scope)}")),
        ["fieldRules"] = JsonSerializer.SerializeToElement(role.FieldRules
            .OrderBy(item => item.ObjectCode, StringComparer.Ordinal).ThenBy(item => item.FieldKey, StringComparer.Ordinal)
            .Select(item => $"{item.ObjectCode}.{item.FieldKey}:{PermissionsDbContext.AccessToStore(item.Access)}")),
        ["userIds"] = JsonSerializer.SerializeToElement(role.Users.Select(item => item.UserId).Order()),
    };

    /// <summary>在 <paramref name="db"/> 的当前事务里写一条角色变更日志；修改而没有任何变化时不写。</summary>
    public static async Task WriteAsync(
        PermissionsDbContext db, string action, Guid roleId, string roleName,
        IReadOnlyDictionary<string, JsonElement>? before, IReadOnlyDictionary<string, JsonElement>? after, CancellationToken cancellationToken)
    {
        var changes = new List<FieldChange>();
        foreach (var key in (before ?? after!).Keys)
        {
            JsonElement? oldValue = before is not null && before.TryGetValue(key, out var previous) ? previous : null;
            JsonElement? newValue = after is not null && after.TryGetValue(key, out var current) ? current : null;
            if (action == AuditActions.Update && oldValue?.GetRawText() == newValue?.GetRawText())
            {
                continue;
            }

            changes.Add(new FieldChange { Field = key, Old = oldValue, New = newValue });
        }

        if (action == AuditActions.Update && changes.Count == 0)
        {
            return;
        }

        await db.WriteAuditAsync(
            new AuditEntry { Category = AuditCategories.Permission, Action = action, ObjectCode = ObjectCode, RecordId = roleId, RecordLabel = roleName, Changes = changes },
            cancellationToken).ConfigureAwait(false);
    }
}
