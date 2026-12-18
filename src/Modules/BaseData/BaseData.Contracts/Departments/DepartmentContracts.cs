namespace BaseData.Contracts.Departments;

/// <summary>部门（PRD F-B07）的精简视图：供用户页、审批流等选择器一次取全部部门；增删改与列表查询走 Schema 记录接口。</summary>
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
