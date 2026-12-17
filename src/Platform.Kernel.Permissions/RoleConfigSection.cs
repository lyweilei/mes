using System.Text.Json.Nodes;
using BuildingBlocks.Errors;
using Microsoft.EntityFrameworkCore;
using Platform.Kernel.ConfigPackages;
using Platform.Kernel.Permissions.Domain;
using Platform.Kernel.Permissions.Persistence;

namespace Platform.Kernel.Permissions;

/// <summary>
/// 配置包的「角色与权限」分区（BE-406）：只含自定义角色（名称、说明、默认数据范围、功能权限、按对象的数据范围、字段规则），
/// 不含成员——成员是租户自己的人。预置角色的权限由代码同步，不进配置包，其他分区用 <c>preset:&lt;键&gt;</c> 引用它们。
/// </summary>
internal sealed class RoleConfigSection(PermissionsDbContext db, PermissionCatalog catalog) : IConfigPackageSection, IConfigRoleReferences
{
    private const string PresetPrefix = "preset:";
    private const string RolePrefix = "role:";

    public string Code => ConfigSections.Roles;

    public int Order => 10;

    public string? IdentityOf(JsonObject content) => content["name"]?.GetValue<string>() is { } name ? RolePrefix + name : null;

    public async Task<IReadOnlyList<ConfigItem>> ExportAsync(CancellationToken cancellationToken)
    {
        var roles = await db.ExecuteInTransactionAsync(
            token => db.Roles.AsNoTracking()
                .Include(role => role.Permissions).Include(role => role.DataScopes).Include(role => role.FieldRules)
                .Where(role => role.PresetKey == null)
                .AsSplitQuery()
                .ToListAsync(token),
            cancellationToken).ConfigureAwait(false);

        return [.. roles.OrderBy(role => role.Name, StringComparer.Ordinal).Select(role => new ConfigItem(
            RolePrefix + role.Name,
            role.Name,
            new JsonObject
            {
                ["name"] = role.Name,
                ["description"] = role.Description,
                ["defaultScope"] = PermissionsDbContext.ScopeToStore(role.DefaultScope),
                ["permissions"] = new JsonArray([.. role.Permissions.Select(item => item.PermissionCode).Order(StringComparer.Ordinal).Select(code => (JsonNode?)code)]),
                ["dataScopes"] = new JsonArray([.. role.DataScopes.OrderBy(item => item.ObjectCode, StringComparer.Ordinal)
                    .Select(item => (JsonNode?)new JsonObject { ["objectCode"] = item.ObjectCode, ["scope"] = PermissionsDbContext.ScopeToStore(item.Scope) })]),
                ["fieldRules"] = new JsonArray([.. role.FieldRules.OrderBy(item => item.ObjectCode, StringComparer.Ordinal).ThenBy(item => item.FieldKey, StringComparer.Ordinal)
                    .Select(item => (JsonNode?)new JsonObject { ["objectCode"] = item.ObjectCode, ["fieldKey"] = item.FieldKey, ["access"] = PermissionsDbContext.AccessToStore(item.Access) })]),
            }))];
    }

    public async Task<Result<ConfigApplyOutcome>> ApplyAsync(IReadOnlyList<ConfigItem> items, ConfigApplyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);

        return await db.ExecuteInTransactionAsync(
            async token =>
            {
                var warnings = new List<ConfigApplyWarning>();
                int created = 0, updated = 0;
                foreach (var item in items)
                {
                    var spec = ParseSpec(item, warnings);
                    if (spec.IsFailure)
                    {
                        return Result.Fail<ConfigApplyOutcome>(spec.Error);
                    }

                    var name = spec.Value.Name?.Trim() ?? string.Empty;
                    var existing = await db.Roles
                        .Include(role => role.Permissions).Include(role => role.Users).Include(role => role.DataScopes).Include(role => role.FieldRules)
                        .AsSplitQuery()
                        .SingleOrDefaultAsync(role => role.Name == name, token).ConfigureAwait(false);
                    if (existing is null)
                    {
                        var role = Role.Create(spec.Value, context.Now, Actor(context));
                        if (role.IsFailure)
                        {
                            return Result.Fail<ConfigApplyOutcome>(role.Error);
                        }

                        db.Roles.Add(role.Value);
                        created++;
                    }
                    else
                    {
                        // 与预置角色同名的自定义角色不可能存在（预置角色名是资源键）；万一撞上则整批失败，不改预置角色
                        var result = existing.Update(spec.Value, context.Now, Actor(context));
                        if (result.IsFailure)
                        {
                            return Result.Fail<ConfigApplyOutcome>(result.Error);
                        }

                        updated++;
                    }
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Ok(new ConfigApplyOutcome(created, updated, warnings));
            },
            result => result.IsSuccess,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ToReferencesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roleIds);
        if (roleIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var rows = await db.ExecuteInTransactionAsync(
            token => db.Roles.AsNoTracking().Where(role => roleIds.Contains(role.Id)).Select(role => new { role.Id, role.Name, role.PresetKey }).ToListAsync(token),
            cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(row => row.Id, row => row.PresetKey is { } key ? PresetPrefix + key : RolePrefix + row.Name);
    }

    public async Task<IReadOnlyDictionary<string, Guid>> ResolveAsync(IReadOnlyCollection<string> references, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(references);
        if (references.Count == 0)
        {
            return new Dictionary<string, Guid>(StringComparer.Ordinal);
        }

        var presets = references.Where(item => item.StartsWith(PresetPrefix, StringComparison.Ordinal)).Select(item => item[PresetPrefix.Length..]).ToList();
        var names = references.Where(item => item.StartsWith(RolePrefix, StringComparison.Ordinal)).Select(item => item[RolePrefix.Length..]).ToList();
        var rows = await db.ExecuteInTransactionAsync(
            token => db.Roles.AsNoTracking()
                .Where(role => (role.PresetKey != null && presets.Contains(role.PresetKey)) || (role.PresetKey == null && names.Contains(role.Name)))
                .Select(role => new { role.Id, role.Name, role.PresetKey })
                .ToListAsync(token),
            cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(row => row.PresetKey is { } key ? PresetPrefix + key : RolePrefix + row.Name, row => row.Id, StringComparer.Ordinal);
    }

    private static Guid? Actor(ConfigApplyContext context) => context.ActorId == Guid.Empty ? null : context.ActorId;

    private Result<RoleSpec> ParseSpec(ConfigItem item, List<ConfigApplyWarning> warnings)
    {
        var content = item.Content;
        var permissions = new List<string>();
        foreach (var code in StringsOf(content["permissions"]))
        {
            if (catalog.Contains(code))
            {
                permissions.Add(code);
            }
            else
            {
                // 目标环境没有这个功能权限（模块未装配）：跳过并提示，不让整个配置包导不进去
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.permission_unknown"));
            }
        }

        var scope = Enum.TryParse<DataScopeKind>(ToPascal(content["defaultScope"]?.GetValue<string>()), out var parsedScope) ? parsedScope : DataScopeKind.Self;
        var dataScopes = new List<RoleDataScopeItem>();
        foreach (var node in content["dataScopes"] as JsonArray ?? [])
        {
            var objectCode = node?["objectCode"]?.GetValue<string>();
            if (objectCode is null || !catalog.ObjectCodes.Contains(objectCode, StringComparer.Ordinal))
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            dataScopes.Add(new RoleDataScopeItem(objectCode, Enum.TryParse<DataScopeKind>(ToPascal(node?["scope"]?.GetValue<string>()), out var itemScope) ? itemScope : DataScopeKind.Self));
        }

        var fieldRules = new List<RoleFieldRuleItem>();
        foreach (var node in content["fieldRules"] as JsonArray ?? [])
        {
            var objectCode = node?["objectCode"]?.GetValue<string>();
            var fieldKey = node?["fieldKey"]?.GetValue<string>();
            var access = node?["access"]?.GetValue<string>();
            if (objectCode is null || fieldKey is null || !catalog.ObjectCodes.Contains(objectCode, StringComparer.Ordinal) || access is not ("hidden" or "readonly"))
            {
                warnings.Add(new ConfigApplyWarning(item.Key, "ui.ops.config_package.warning.object_unknown"));
                continue;
            }

            fieldRules.Add(new RoleFieldRuleItem(objectCode, fieldKey, PermissionsDbContext.AccessFromStore(access)));
        }

        return new RoleSpec(content["name"]?.GetValue<string>(), content["description"]?.GetValue<string>(), scope, permissions, dataScopes, fieldRules);
    }

    private static IEnumerable<string> StringsOf(JsonNode? node) =>
        node is JsonArray array ? array.Select(value => value?.GetValue<string>()).OfType<string>() : [];

    /// <summary>存储名（<c>department_and_children</c>）→ 枚举名（<c>DepartmentAndChildren</c>）。</summary>
    private static string ToPascal(string? stored) =>
        string.Concat((stored ?? string.Empty).Split('_', StringSplitOptions.RemoveEmptyEntries).Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
}
