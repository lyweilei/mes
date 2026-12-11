using BuildingBlocks.Concurrency;
using BuildingBlocks.Errors;
using BuildingBlocks.MultiTenancy;
using Platform.Kernel.Errors;

namespace Platform.Kernel.Permissions.Domain;

/// <summary>角色（F-K07），表 <c>kernel.role</c>。一个用户可有多个角色；预置角色（<see cref="PresetKey"/> 非空）不可改、不可删。</summary>
internal sealed class Role : ITenantOwned, IVersioned
{
    public const int NameMaxLength = 50;

    public const int DescriptionMaxLength = 200;

    private readonly List<RolePermission> _permissions = [];
    private readonly List<RoleUser> _users = [];
    private readonly List<RoleDataScope> _dataScopes = [];
    private readonly List<RoleFieldRule> _fieldRules = [];

    private Role()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>角色名称，租户内唯一。预置角色存其显示名资源键（<c>enum.kernel.preset_role.{键}</c>）。</summary>
    public string Name { get; private set; } = "";

    public string? Description { get; private set; }

    /// <summary>预置角色键（<see cref="PresetRoles"/>），自建角色为空。</summary>
    public string? PresetKey { get; private set; }

    /// <summary>默认数据范围，适用于没有单独设置的业务对象。</summary>
    public DataScopeKind DefaultScope { get; private set; } = DataScopeKind.Self;

    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public uint Version { get; private set; }

    public bool IsPreset => PresetKey is not null;

    public bool IsAdmin => PresetKey == PresetRoles.Admin;

    public IReadOnlyList<RolePermission> Permissions => _permissions;

    public IReadOnlyList<RoleUser> Users => _users;

    public IReadOnlyList<RoleDataScope> DataScopes => _dataScopes;

    public IReadOnlyList<RoleFieldRule> FieldRules => _fieldRules;

    public static Result<Role> Create(RoleSpec spec, DateTimeOffset now, Guid? userId)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (Validate(spec) is { } error)
        {
            return error;
        }

        var role = new Role { Id = Guid.CreateVersion7(), CreatedAt = now, CreatedBy = userId };
        role.Apply(spec, now, userId);
        return role;
    }

    /// <summary>创建预置角色（开通租户时）。名称用资源键，不经名称校验。</summary>
    public static Role CreatePreset(string presetKey, DataScopeKind scope, IEnumerable<string> permissions, DateTimeOffset now)
    {
        var role = new Role
        {
            Id = Guid.CreateVersion7(),
            Name = PresetRoles.NameKey(presetKey),
            PresetKey = presetKey,
            DefaultScope = scope,
            CreatedAt = now,
            UpdatedAt = now,
        };
        role.SetPermissions(permissions);
        return role;
    }

    public Result Update(RoleSpec spec, DateTimeOffset now, Guid? userId)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (IsPreset)
        {
            return PermErrors.PresetRoleReadonly;
        }

        if (Validate(spec) is { } error)
        {
            return error;
        }

        Apply(spec, now, userId);
        return Result.Ok();
    }

    /// <summary>预置角色的功能权限随模块声明同步（模块新增权限项后），不属于用户修改。</summary>
    public void SyncPresetPermissions(IEnumerable<string> permissions, DataScopeKind scope)
    {
        SetPermissions(permissions);
        DefaultScope = scope;
    }

    public Result SetUsers(IEnumerable<Guid> userIds, DateTimeOffset now, Guid? userId)
    {
        if (IsPreset)
        {
            return PermErrors.PresetRoleReadonly;
        }

        var wanted = userIds.ToHashSet();
        _users.RemoveAll(item => !wanted.Contains(item.UserId));
        foreach (var id in wanted.Where(id => _users.TrueForAll(item => item.UserId != id)))
        {
            _users.Add(new RoleUser(Id, id));
        }

        Touch(now, userId);
        return Result.Ok();
    }

    /// <summary>把用户加入（预置角色用；幂等）。</summary>
    public void AddUser(Guid userId)
    {
        if (_users.TrueForAll(item => item.UserId != userId))
        {
            _users.Add(new RoleUser(Id, userId));
        }
    }

    private static AppError? Validate(RoleSpec spec)
    {
        var errors = new List<FieldError>();
        var name = spec.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            errors.Add(FieldError.Validation("name", "validation.required"));
        }
        else if (name.Length > NameMaxLength)
        {
            errors.Add(FieldError.Validation("name", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = NameMaxLength }));
        }

        if (spec.Description is { Length: > DescriptionMaxLength })
        {
            errors.Add(FieldError.Validation("description", "validation.max_length", new Dictionary<string, object?>(StringComparer.Ordinal) { ["max"] = DescriptionMaxLength }));
        }

        return errors.Count == 0 ? null : AppError.Validation(errors);
    }

    private void Apply(RoleSpec spec, DateTimeOffset now, Guid? userId)
    {
        Name = spec.Name!.Trim(); // Validate 已确认非空
        Description = string.IsNullOrWhiteSpace(spec.Description) ? null : spec.Description.Trim();
        DefaultScope = spec.DefaultScope;
        SetPermissions(spec.Permissions);

        _dataScopes.Clear();
        _dataScopes.AddRange(spec.DataScopes.GroupBy(item => item.ObjectCode, StringComparer.Ordinal)
            .Select(group => new RoleDataScope(Id, group.Key, group.Last().Scope)));

        _fieldRules.Clear();
        _fieldRules.AddRange(spec.FieldRules
            .GroupBy(item => (item.ObjectCode, item.FieldKey))
            .Select(group => new RoleFieldRule(Id, group.Key.ObjectCode, group.Key.FieldKey, group.Last().Access)));

        Touch(now, userId);
    }

    private void SetPermissions(IEnumerable<string> codes)
    {
        var wanted = codes.ToHashSet(StringComparer.Ordinal);
        _permissions.RemoveAll(item => !wanted.Contains(item.PermissionCode));
        foreach (var code in wanted.Where(code => _permissions.TrueForAll(item => item.PermissionCode != code)))
        {
            _permissions.Add(new RolePermission(Id, code));
        }
    }

    private void Touch(DateTimeOffset now, Guid? userId)
    {
        UpdatedAt = now;
        UpdatedBy = userId;
    }
}

/// <summary>创建 / 修改角色的内容（不含成员）。</summary>
internal sealed record RoleSpec(
    string? Name,
    string? Description,
    DataScopeKind DefaultScope,
    IReadOnlyCollection<string> Permissions,
    IReadOnlyCollection<RoleDataScopeItem> DataScopes,
    IReadOnlyCollection<RoleFieldRuleItem> FieldRules);

internal sealed record RoleDataScopeItem(string ObjectCode, DataScopeKind Scope);

internal sealed record RoleFieldRuleItem(string ObjectCode, string FieldKey, FieldAccessKind Access);

internal sealed class RolePermission(Guid roleId, string permissionCode) : ITenantOwned
{
    public Guid RoleId { get; private set; } = roleId;

    public string PermissionCode { get; private set; } = permissionCode;

    public Guid TenantId { get; private set; }
}

internal sealed class RoleUser(Guid roleId, Guid userId) : ITenantOwned
{
    public Guid RoleId { get; private set; } = roleId;

    public Guid UserId { get; private set; } = userId;

    public Guid TenantId { get; private set; }
}

/// <summary>某业务对象单独设定的数据范围。</summary>
internal sealed class RoleDataScope(Guid roleId, string objectCode, DataScopeKind scope) : ITenantOwned
{
    public Guid RoleId { get; private set; } = roleId;

    public string ObjectCode { get; private set; } = objectCode;

    public DataScopeKind Scope { get; private set; } = scope;

    public Guid TenantId { get; private set; }
}

/// <summary>字段权限：没有记录即可编辑。</summary>
internal sealed class RoleFieldRule(Guid roleId, string objectCode, string fieldKey, FieldAccessKind access) : ITenantOwned
{
    public Guid RoleId { get; private set; } = roleId;

    public string ObjectCode { get; private set; } = objectCode;

    public string FieldKey { get; private set; } = fieldKey;

    public FieldAccessKind Access { get; private set; } = access;

    public Guid TenantId { get; private set; }
}
