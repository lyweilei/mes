namespace Platform.Kernel.Permissions;

/// <summary>角色列表项。</summary>
public sealed record RoleSummaryDto
{
    public required Guid Id { get; init; }

    /// <summary>名称；预置角色为资源键，前端应显示 <see cref="NameKey"/> 对应文案。</summary>
    public required string Name { get; init; }

    /// <summary>预置角色的名称资源键；自建角色为空。</summary>
    public string? NameKey { get; init; }

    public string? Description { get; init; }

    public required bool IsPreset { get; init; }

    /// <summary>预置角色键：<c>admin</c> / <c>process_engineer</c> / <c>shop_supervisor</c> / <c>shop_worker</c>。</summary>
    public string? PresetKey { get; init; }

    public required int UserCount { get; init; }

    public required long Version { get; init; }
}

/// <summary>角色详情。</summary>
public sealed record RoleDto
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public string? NameKey { get; init; }

    public string? Description { get; init; }

    public required bool IsPreset { get; init; }

    public string? PresetKey { get; init; }

    /// <summary>默认数据范围：<c>self</c> / <c>department</c> / <c>department_and_children</c> / <c>all</c>。</summary>
    public required string DefaultScope { get; init; }

    /// <summary>功能权限项。租户管理员预置角色隐含全部权限，这里列出当前目录的全部项。</summary>
    public required IReadOnlyList<string> Permissions { get; init; }

    /// <summary>按业务对象单独设定的数据范围，没有出现的对象用默认范围。</summary>
    public required IReadOnlyList<DataScopeRuleDto> DataScopes { get; init; }

    public required IReadOnlyList<FieldRuleDto> FieldRules { get; init; }

    public required IReadOnlyList<Guid> UserIds { get; init; }

    public required long Version { get; init; }
}

public sealed record DataScopeRuleDto
{
    public required string ObjectCode { get; init; }

    public required string Scope { get; init; }
}

public sealed record FieldRuleDto
{
    public required string ObjectCode { get; init; }

    /// <summary>字段键，如 <c>name</c>、<c>ext.color</c>。</summary>
    public required string FieldKey { get; init; }

    /// <summary><c>hidden</c> / <c>readonly</c>；没有规则即可编辑。</summary>
    public required string Access { get; init; }
}

/// <summary>新增 / 修改角色（成员另用 <c>PUT …/users</c> 设置）。</summary>
public sealed record SaveRoleRequest
{
    public string? Name { get; init; }

    public string? Description { get; init; }

    /// <summary>缺省为 <c>self</c>。</summary>
    public string? DefaultScope { get; init; }

    public IReadOnlyList<string>? Permissions { get; init; }

    public IReadOnlyList<DataScopeRuleDto>? DataScopes { get; init; }

    public IReadOnlyList<FieldRuleDto>? FieldRules { get; init; }

    /// <summary>修改时必填；新增时省略。</summary>
    public long? Version { get; init; }
}

/// <summary>复制角色（含预置角色）：产出同样权限的自建角色。</summary>
public sealed record CopyRoleRequest
{
    public string? Name { get; init; }
}

/// <summary>设置角色成员（整体替换）。</summary>
public sealed record SetRoleUsersRequest
{
    public IReadOnlyList<Guid>? UserIds { get; init; }

    public long? Version { get; init; }
}

/// <summary>权限目录：全部功能权限项（模块声明 + 内核自带）。</summary>
public sealed record PermissionCatalogDto
{
    public required IReadOnlyList<PermissionItemDto> Items { get; init; }

    /// <summary>可单独设定数据范围 / 字段权限的业务对象代码。</summary>
    public required IReadOnlyList<string> ObjectCodes { get; init; }
}

public sealed record PermissionItemDto
{
    public required string Code { get; init; }

    /// <summary>显示名资源键。</summary>
    public required string NameKey { get; init; }

    /// <summary>所属模块代码；内核自带的为 <c>kernel</c>。</summary>
    public required string Module { get; init; }
}

/// <summary>当前用户的功能权限，前端据此显示 / 隐藏入口与按钮（真正的拦截在后端）。</summary>
public sealed record MyPermissionsDto
{
    public required bool IsAdmin { get; init; }

    /// <summary>拥有的权限项；<see cref="IsAdmin"/> 时为目录里的全部项。</summary>
    public required IReadOnlyList<string> Codes { get; init; }
}
