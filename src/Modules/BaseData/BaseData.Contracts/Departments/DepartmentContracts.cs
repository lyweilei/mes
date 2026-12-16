namespace BaseData.Contracts.Departments;

/// <summary>部门（PRD F-B07）。</summary>
public sealed record DepartmentDto
{
    public required Guid Id { get; init; }

    public required string Code { get; init; }

    public required string Name { get; init; }

    /// <summary>上级部门；为空即顶级部门。</summary>
    public Guid? ParentId { get; init; }

    /// <summary>负责人（用户）；为空表示未设置。</summary>
    public Guid? LeaderUserId { get; init; }

    public required bool IsEnabled { get; init; }

    /// <summary>乐观并发版本，修改时带回。</summary>
    public required long Version { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>新增 / 修改部门。</summary>
public sealed record SaveDepartmentRequest
{
    /// <summary>部门编码；新增时必填，修改时只能与原值相同。</summary>
    public string? Code { get; init; }

    public string? Name { get; init; }

    public Guid? ParentId { get; init; }

    public Guid? LeaderUserId { get; init; }

    /// <summary>启用状态，缺省为启用。</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>修改时必填，与库中不一致返回 409；新增时省略。</summary>
    public long? Version { get; init; }
}

/// <summary>部门列表：租户的全部部门（平铺，按编码排序），前端按 <c>parentId</c> 组树。</summary>
public sealed record DepartmentListResponse
{
    public required IReadOnlyList<DepartmentDto> Items { get; init; }
}

/// <summary>当前用户所属的部门（只含启用的），供「提交审批时选部门」等场景使用。</summary>
public sealed record MyDepartmentDto
{
    public required Guid Id { get; init; }

    public required string Code { get; init; }

    public required string Name { get; init; }
}

/// <summary>当前用户所属的启用部门（按编码排序）。</summary>
public sealed record MyDepartmentListResponse
{
    public required IReadOnlyList<MyDepartmentDto> Items { get; init; }
}
